"""Verify secure external enrollment and live refresh with the Windows Unity player."""

import argparse
import datetime
import hashlib
import json
import os
from pathlib import Path
import re
import socket
import ssl
import subprocess
import tempfile
import urllib.request
import uuid

from cryptography import x509
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import rsa
from cryptography.hazmat.primitives.serialization import pkcs12
from cryptography.x509.oid import NameOID

from verify_dedicated_windows import PROXY_FREE, ROOT, wait_for


def create_test_certificate(area):
    key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
    name = x509.Name([x509.NameAttribute(NameOID.COMMON_NAME, "BNSM verification")])
    now = datetime.datetime.now(datetime.timezone.utc)
    cert = (x509.CertificateBuilder().subject_name(name).issuer_name(name).public_key(key.public_key())
            .serial_number(x509.random_serial_number()).not_valid_before(now - datetime.timedelta(hours=1))
            .not_valid_after(now + datetime.timedelta(days=1)).sign(key, hashes.SHA256()))
    output = area / "verification.pfx"
    output.write_bytes(pkcs12.serialize_key_and_certificates(b"verification", key, cert, None,
                                                             serialization.NoEncryption()))
    return output, cert.fingerprint(hashes.SHA256()).hex().upper()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("host", type=Path)
    parser.add_argument("client", type=Path)
    args = parser.parse_args()
    host_binary, game_binary = args.host.resolve(), args.client.resolve()
    area = Path(tempfile.mkdtemp(prefix="secure-native-", dir=ROOT / "Verification"))
    print(area, flush=True)
    cert, fingerprint = create_test_certificate(area)
    storage = area / "ServerData"
    with socket.socket() as reserved:
        reserved.bind(("127.0.0.1", 0))
        port = reserved.getsockname()[1]
    admin = f"http://127.0.0.1:{port}"

    def health():
        try:
            with PROXY_FREE.open(admin + "/health", timeout=2) as response:
                return json.load(response)
        except OSError:
            return None

    def command(*words, expected_process=0):
        body = json.dumps({"id": str(uuid.uuid4()), "arguments": words, "expectedProcess": expected_process})
        req = urllib.request.Request(admin + "/admin/command", data=body.encode(), headers={
            "Content-Type": "application/json", "X-Bnsm-Admin": (storage / "admin-key.txt").read_text().strip()})
        with PROXY_FREE.open(req, timeout=5) as response:
            result = json.load(response)
        assert result["ok"], result.get("message")
        return result

    launch = (["dotnet", str(host_binary)] if host_binary.suffix == ".dll" else [str(host_binary)]) + [
        "--dedicated", "--content-root", str(ROOT / "WindowsPreview"), "--save-root", str(storage),
        "--directory-port", "0", "--login-port", "0", "--game-port", "0", "--debug-port", str(port)]

    def start_host(log_name, secure):
        log = (area / log_name).open("wb")
        args = launch + (["--tls-certificate", str(cert)] if secure else [])
        with log:
            return subprocess.Popen(args, stdout=log, stderr=subprocess.STDOUT, creationflags=subprocess.CREATE_NO_WINDOW)

    def stop_host(host):
        if host.poll() is None:
            try:
                command("stop", expected_process=host.pid)
                assert host.wait(timeout=15) == 0
            finally:
                if host.poll() is None:
                    host.terminate()
                    host.wait(10)

    def launch_client(name, host, credential="", pin=""):
        env = dict(os.environ, BNSM_CONNECTION_MODE="external", BNSM_CONNECTION_HOST="127.0.0.1",
                   BNSM_CONNECTION_PORT=str(host["directoryPort"]), BNSM_CONNECTION_IDENTITY=credential,
                   BNSM_CONNECTION_CERTIFICATE_PIN=pin)
        env.pop("BNSM_CONTENT_SELECTION", None)
        log = area / (name + ".log")
        client = subprocess.Popen([str(game_binary), "-batchmode", "-nographics", "-bnsm-probe",
                                   "-bnsm-autoconnect", "-bnsm-account-refresh-probe", "-logFile", str(log)],
                                  cwd=game_binary.parent, env=env, creationflags=subprocess.CREATE_NO_WINDOW)
        return client, log

    def check_log(log, condition):
        if log.is_file():
            return condition(log.read_text("utf-8", errors="replace"))
        return None

    def finish_client(client):
        if client.poll() is None:
            client.terminate()
            client.wait(10)

    legacy = start_host("legacy-host.log", secure=False)
    try:
        ready = wait_for(health, legacy, "Legacy host failed to start")
        client, log = launch_client("before-migration", ready)
        try:
            wait_for(lambda: check_log(log, lambda data: "scene=Game;" in data), client, "Legacy login failed")
            player_file = Path(ready["saveProfile"]["directory"]) / "players.json"
            before = json.loads(player_file.read_text("utf-8-sig"))[0]
        finally:
            finish_client(client)
    finally:
        stop_host(legacy)

    host = start_host("secure-host.log", secure=True)
    try:
        ready = wait_for(health, host, "TLS host failed to start")
        assert ready["secure"] and ready["certificateSha256"] == fingerprint
        assert Path(ready["saveProfile"]["directory"]) / "players.json" == player_file
        context = ssl.SSLContext(ssl.PROTOCOL_TLS_CLIENT)
        context.check_hostname = False
        context.verify_mode = ssl.CERT_NONE
        for port_name in ("directoryPort", "loginPort", "gamePort"):
            with socket.create_connection(("127.0.0.1", ready[port_name]), timeout=4) as raw:
                with context.wrap_socket(raw, server_hostname="127.0.0.1") as stream:
                    assert hashlib.sha256(stream.getpeercert(binary_form=True)).hexdigest().upper() == fingerprint
        uid = str(before["Uid"])
        enrollment = command("invite", uid)
        assert enrollment["account"] == before["Account"]
        identity = enrollment["account"] + ":" + enrollment["credential"]
        client, log = launch_client("live-refresh", ready, identity, fingerprint)
        try:
            baseline = wait_for(lambda: check_log(log, lambda data: re.search(
                r"BNSM_CLIENT_PROBE .*scene=Game;[^\r\n]+; level=(\d+); gold=(\d+); fragments=(\d+)", data)),
                client, "Native TLS login with the migrated UID failed")
            initial_level, initial_gold, initial_fragments = map(int, baseline.groups())
            assert initial_level == before["Level"] and initial_gold == before["Gold"]
            command("give", uid, "205081296", "3")
            command("level", uid, "60")
            command("currency", uid, "gold", "+50000")
            expected = f"; level=60; gold={initial_gold + 50000}; fragments={initial_fragments + 3}"
            wait_for(lambda: check_log(log, lambda data: expected in data), client,
                     "Unity did not apply the account and inventory refresh", timeout=44)
            assert health()["processId"] == host.pid
            command("revoke", uid)
        finally:
            finish_client(client)

        denied, log = launch_client("revoked-login", ready, identity, fingerprint)
        try:
            wait_for(lambda: check_log(area / "secure-host.log", lambda data: "LS_LOGIN_FAIL" in data),
                     denied, "Revoked credential was not rejected")
        finally:
            finish_client(denied)
        saved = json.loads(player_file.read_text("utf-8-sig"))
        assert len(saved) == 1 and saved[0]["Uid"] == before["Uid"]
        assert not saved[0].get("ExternalCredentialHash") and saved[0]["AccountRevision"] == 2
        assert saved[0]["InventoryRevision"] == 1 and identity not in player_file.read_text("utf-8-sig")
    finally:
        stop_host(host)
    print("SECURE_NATIVE_PASSED legacy migration, 3 TLS endpoints, live refresh, and revoked login")


if __name__ == "__main__":
    main()
