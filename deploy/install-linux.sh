#!/usr/bin/env bash
#
# Build, publish and install the wgobfs daemon as a systemd template service.
#
# Usage:
#   sudo ./install-linux.sh [server|client] [runtime-id]
#
# Examples:
#   sudo ./install-linux.sh server            # installs + enables wgobfs@server
#   sudo ./install-linux.sh client linux-arm64
#
set -euo pipefail

INSTANCE="${1:-server}"          # server | client (matches /etc/wgobfs/<instance>.json)
RID="${2:-linux-x64}"            # linux-x64 | linux-arm64 | linux-musl-x64 ...

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
DAEMON_PROJ="$REPO_ROOT/src/WgObfuscator.Daemon/WgObfuscator.Daemon.csproj"

INSTALL_DIR="/opt/wgobfs"
CONFIG_DIR="/etc/wgobfs"
UNIT_DST="/etc/systemd/system/wgobfs@.service"

if [[ $EUID -ne 0 ]]; then
  echo "Please run as root (sudo)." >&2
  exit 1
fi

if ! command -v dotnet >/dev/null 2>&1; then
  echo "The .NET 10 SDK is required to build. Install it first: https://dotnet.microsoft.com/download" >&2
  exit 1
fi

echo ">> Publishing self-contained ($RID) ..."
PUBLISH_DIR="$(mktemp -d)"
dotnet publish "$DAEMON_PROJ" \
  -c Release \
  -r "$RID" \
  --self-contained true \
  -p:PublishSingleFile=true \
  -o "$PUBLISH_DIR"

echo ">> Installing binary to $INSTALL_DIR ..."
install -d "$INSTALL_DIR"
install -m 0755 "$PUBLISH_DIR/wgobfs" "$INSTALL_DIR/wgobfs"
rm -rf "$PUBLISH_DIR"

echo ">> Installing systemd unit to $UNIT_DST ..."
install -m 0644 "$SCRIPT_DIR/wgobfs@.service" "$UNIT_DST"

echo ">> Setting up config dir $CONFIG_DIR ..."
install -d -m 0750 "$CONFIG_DIR"
CFG_SRC="$SCRIPT_DIR/config.$INSTANCE.json"
CFG_DST="$CONFIG_DIR/$INSTANCE.json"
if [[ -f "$CFG_SRC" && ! -f "$CFG_DST" ]]; then
  install -m 0640 "$CFG_SRC" "$CFG_DST"
  echo "   Wrote example config to $CFG_DST — EDIT IT (set PreSharedKey, addresses, ports)."
else
  echo "   Keeping existing $CFG_DST (or no example found)."
fi

echo ">> Enabling wgobfs@$INSTANCE ..."
systemctl daemon-reload
systemctl enable "wgobfs@$INSTANCE"

cat <<EOF

Done.

Next steps:
  1. Edit the config:      sudo nano $CONFIG_DIR/$INSTANCE.json
  2. Start the service:    sudo systemctl start wgobfs@$INSTANCE
  3. Check status/logs:    systemctl status wgobfs@$INSTANCE
                           journalctl -u wgobfs@$INSTANCE -f

You can run several instances side by side, each with its own config file:
  /etc/wgobfs/server.json  -> wgobfs@server
  /etc/wgobfs/client.json  -> wgobfs@client
EOF
