#!/usr/bin/env bash
set -euo pipefail
if [[ $(id -u) -ne 0 ]]; then exec sudo -- "$0" "$@"; fi
. /etc/os-release
if [[ "$ID" != ubuntu ]]; then echo '此脚本用于Ubuntu。' >&2; exit 2; fi
case "$VERSION_ID" in
  22.04) icu=libicu70; ssl=libssl3 ;;
  24.04) icu=libicu74; ssl=libssl3t64 ;;
  26.04) icu=libicu78; ssl=libssl3t64 ;;
  *) echo '请参考README中的.NET依赖文档安装系统库。' >&2; exit 2 ;;
esac
apt-get update
apt-get install -y python3 ca-certificates libc6 libgcc-s1 libgssapi-krb5-2 "$icu" "$ssl" libstdc++6 tzdata zlib1g libbrotli1
