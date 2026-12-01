#!/usr/bin/env bash
# Step 9: install the Atlist BLE server as a systemd service, so it starts on
# boot and restarts if it crashes. Run ON THE UNO Q, with sudo:
#
#   sudo ./install-service.sh
#
# It fills atlist-ble-server.service in from the current checkout + venv and
# installs it as a *system* service (starts without anyone logging in). Re-run
# after moving the checkout or the venv; it rewrites the unit from current paths.
# Override the venv with ATLIST_VENV=/path sudo -E ./install-service.sh
set -euo pipefail

SERVICE_NAME=atlist-ble-server.service
HERE="$(cd "$(dirname "$0")" && pwd)"            # .../device/server
TEMPLATE="$HERE/$SERVICE_NAME"

[ "$(id -u)" -eq 0 ] || { echo "Run with sudo (installs a system unit)." >&2; exit 1; }
[ -f "$TEMPLATE" ] || { echo "Missing $TEMPLATE" >&2; exit 1; }

# Run as the checkout's owner, not root.
RUN_USER="$(stat -c %U "$HERE")"
PYTHON="${ATLIST_VENV:-/home/$RUN_USER/atlist-venv}/bin/python"
[ -x "$PYTHON" ] || {
  echo "No venv python at $PYTHON." >&2
  echo "Make it, or set ATLIST_VENV: $PYTHON -m pip install -r $HERE/requirements.txt" >&2
  exit 1
}

DEST="/etc/systemd/system/$SERVICE_NAME"
sed -e "s|@USER@|$RUN_USER|g" \
    -e "s|@WORKDIR@|$HERE|g" \
    -e "s|@PYTHON@|$PYTHON|g" \
    "$TEMPLATE" > "$DEST"
echo "Wrote $DEST:"
echo "----------------------------------------"
cat "$DEST"
echo "----------------------------------------"

systemctl daemon-reload
systemctl enable --now "$SERVICE_NAME"
echo
systemctl --no-pager --full status "$SERVICE_NAME" || true
echo
echo "Installed. Checkpoint: power-cycle the board; it should advertise"
echo "(Checklist-XXXX) without anyone logging in."
echo "Follow logs with:  journalctl -u $SERVICE_NAME -f"
