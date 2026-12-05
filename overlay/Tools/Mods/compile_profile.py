"""Compile selected declarative BNSM mods into one client/server build profile."""

import argparse
import json
import os
from pathlib import Path
import re
import tempfile
from zipfile import BadZipFile, ZipFile
import data_mods


CONTENT_DIRECTORY = Path("Project/Assets/Resources/LocalContent")
MANIFEST_SIZE_LIMIT = 64 * 1024
MOD_ID = re.compile(r"[a-z][a-z0-9-]*(?:\.[a-z0-9][a-z0-9-]*)+", re.ASCII)
TOOLS_ID = "qingmo.local-tools"
ADVENTURE_MATERIALS_ID = "qingmo.adventure-material-drops"
BASE_ID = "qingmo.base"


def unique_fields(pairs):
    fields = dict(pairs)
    if len(fields) != len(pairs):
        raise ValueError("Duplicate JSON field in content data")
    return fields


def read_mod(path):
    if path.suffix.lower() == ".json":
        with path.open("rb") as source:
            contents = source.read(MANIFEST_SIZE_LIMIT + 1)
    else:
        with ZipFile(path) as archive:
            manifest = archive.getinfo("manifest.json")
            if manifest.file_size > MANIFEST_SIZE_LIMIT:
                raise ValueError(f"Manifest exceeds {MANIFEST_SIZE_LIMIT} bytes: {path.name}")
            with archive.open(manifest) as source:
                contents = source.read(MANIFEST_SIZE_LIMIT + 1)
            mod = json.loads(contents.decode("utf-8-sig"), object_pairs_hook=unique_fields)
            if isinstance(mod, dict) and mod.get("Requires") == data_mods.REQUIREMENT:
                data_mods.archive(mod, archive.read, archive.namelist())
                return mod
            if archive.namelist() != ["manifest.json"]:
                raise ValueError(f"Unsupported ZIP contents: {path.name}")
    if len(contents) > MANIFEST_SIZE_LIMIT:
        raise ValueError(f"Manifest exceeds {MANIFEST_SIZE_LIMIT} bytes: {path.name}")
    return json.loads(contents.decode("utf-8-sig"), object_pairs_hook=unique_fields)


def integer(value, minimum, maximum=2**31 - 1):
    return type(value) is int and minimum <= value <= maximum


def validate_mod(mod, pack, seen_mods, patch_owners):
    if isinstance(mod, dict) and mod.get("Requires") == data_mods.REQUIREMENT:
        data_mods.manifest(mod)
        if mod['Id'] in seen_mods:
            raise ValueError('Duplicate mod ID')
        seen_mods.add(mod['Id'])
        return
    if not isinstance(mod, dict) or mod.keys() != {"Id", "Version", "Requires", "RequiresVersion", "Patches"}:
        raise ValueError("Expected Id, Version, Requires, RequiresVersion and Patches")
    mod_id = mod["Id"]
    if not isinstance(mod_id, str) or len(mod_id) > 80 or not MOD_ID.fullmatch(mod_id):
        raise ValueError("Invalid mod ID")
    if mod_id in seen_mods:
        raise ValueError(f"Duplicate content package: {mod_id}")
    if not integer(mod["Version"], 1) or not integer(mod["RequiresVersion"], 1):
        raise ValueError(f"Invalid package version in {mod_id}")
    if mod_id in (TOOLS_ID, ADVENTURE_MATERIALS_ID):
        if mod["Version"] != 1 or mod["Requires"] != BASE_ID or mod["RequiresVersion"] != 1 or mod["Patches"] != []:
            raise ValueError(f"Unsupported manifest for {mod_id}")
        seen_mods.add(mod_id)
        return
    if mod["Requires"] != pack["Id"] or mod["RequiresVersion"] != pack["Version"]:
        raise ValueError(f"{mod_id} requires a different version of {pack['Id']}")
    if not isinstance(mod["Patches"], list) or not mod["Patches"]:
        raise ValueError(f"No card patches in {mod_id}")
    for patch in mod["Patches"]:
        if not isinstance(patch, dict) or patch.keys() != {"CardId", "FirstSkillDamagePercent"}:
            raise ValueError(f"Unsupported card patch in {mod_id}")
        card_id = patch["CardId"]
        if not integer(card_id, 1) or card_id != pack["CardId"]:
            raise ValueError(f"{mod_id} targets a card absent from its required package")
        if not integer(patch["FirstSkillDamagePercent"], 50, 200):
            raise ValueError(f"FirstSkillDamagePercent must be an integer from 50 to 200 in {mod_id}")
        if card_id in patch_owners:
            raise ValueError(f"Conflicting card patch in {mod_id} and {patch_owners[card_id]}")
        patch_owners[card_id] = mod_id
    seen_mods.add(mod_id)


def compile_profile(content, sources):
    pack = json.loads((content / "Hong.json").read_text(encoding="utf-8-sig"), object_pairs_hook=unique_fields)
    mods, seen_mods, patch_owners = [], {pack["Id"], BASE_ID}, {}
    for source in sources:
        mod = read_mod(source)
        validate_mod(mod, pack, seen_mods, patch_owners)
        mods.append(mod)
    mods.sort(key=lambda mod: mod["Id"])
    if any(mod.get('Requires') == data_mods.REQUIREMENT for mod in mods) and any(mod['Patches'] for mod in mods):
        raise ValueError('Legacy gameplay mods and data mods cannot be enabled together')
    data = {"Version": 1, "Mods": mods}
    return json.dumps(data, ensure_ascii=False, indent=2, sort_keys=True) + "\n"


def write_profile(output, data):
    with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", newline="\n",
                                     dir=output.parent, prefix=".content-profile-", delete=False) as target:
        temporary = Path(target.name)
        try:
            target.write(data)
            target.close()
            os.replace(temporary, output)
        finally:
            temporary.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--mod", type=Path, action="append", default=[], help="Manifest JSON or mod ZIP")
    parser.add_argument("--check", action="store_true", help="Validate without changing the workspace profile")
    args = parser.parse_args()
    content = args.workspace.resolve() / CONTENT_DIRECTORY
    output = content / "Profile.json"
    try:
        data = compile_profile(content, args.mod)
        if args.check:
            print(data, end="")
        else:
            write_profile(output, data)
            print(f"Selected {len(args.mod)} mod(s): {output}")
    except (OSError, ValueError, KeyError, BadZipFile, RuntimeError, NotImplementedError) as error:
        parser.exit(1, f"Content profile failed: {error}\n")


if __name__ == "__main__":
    main()
