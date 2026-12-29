#!/bin/bash
# Runs on the Raspberry Pi, started by deploy.ps1 in the folder with the uploaded files.
set -eu
UPLOAD=$(cd "$(dirname "$0")" && pwd)
APP=/home/pi/Charger
UNIT=/etc/systemd/system/charger.service
BACKUPS=/home/pi/Charger-backups
BACKUP=$BACKUPS/$(date +%Y%m%d-%H%M%S)

mkdir "$UPLOAD/new"
tar xzf "$UPLOAD/charger.tar.gz" -C "$UPLOAD/new"
chmod +x "$UPLOAD/new/Charger"

if [ -f $APP/config/ChargerConfig.xml ]; then
    sudo cp -a $APP/config "$UPLOAD/new/config"
elif [ -f "$UPLOAD/ChargerConfig.xml" ]; then
    mkdir "$UPLOAD/new/config"
    cp "$UPLOAD/ChargerConfig.xml" "$UPLOAD/new/config/"
else
    echo "ERROR: No ChargerConfig.xml on the Raspberry Pi and none in Deploy/local. Nothing was changed."
    exit 1
fi
# Placeholders are only allowed in the public repository.
if grep -q 'xX[A-Za-z]*Xx' "$UPLOAD/new/config/ChargerConfig.xml"; then
    echo "ERROR: ChargerConfig.xml still contains placeholders. Nothing was changed."
    exit 1
fi

start_and_check() {
    local since
    since=$(date '+%F %T')
    sudo systemctl daemon-reload
    sudo systemctl enable --quiet charger.service
    sudo systemctl start charger.service
    for _ in $(seq 30); do
        sleep 1
        if sudo journalctl -u charger.service --since "$since" --no-pager | grep -q 'MQTT connected'; then
            sleep 5
            [ "$(systemctl is-active charger.service)" = active ] && [ "$(systemctl show -p NRestarts --value charger.service)" = 0 ]
            return
        fi
    done
    return 1
}

echo "Stopping the service (the relays are switched off) ..."
if [ -f $UNIT ]; then sudo systemctl stop charger.service; fi
if [ -d $APP ]; then
    [ -d $APP/data ] && sudo cp -a $APP/data "$UPLOAD/new/data"
    mkdir -p "$BACKUP"
    sudo mv $APP "$BACKUP/Charger"
    [ -f $UNIT ] && sudo cp -a $UNIT "$BACKUP/charger.service"
    echo "Backup: $BACKUP"
fi
mv "$UPLOAD/new" $APP
sudo cp "$UPLOAD/charger.service" $UNIT
sudo chown root:root $UNIT
sudo chmod 644 $UNIT

echo "Starting the new version ..."
if start_and_check; then
    echo "OK: The charger is running and connected to Home Assistant."
    # Only backups of this script, the newest 5 are kept.
    ls -1d $BACKUPS/[0-9]*-[0-9]* 2>/dev/null | head -n -5 | while read -r old; do sudo rm -rf "$old"; done
    exit 0
fi

echo "ERROR: The new version does not work:"
sudo journalctl -u charger.service -n 25 --no-pager || true
if [ -d "$BACKUP/Charger" ]; then
    echo "Restoring the previous version ..."
    sudo systemctl stop charger.service || true
    sudo mv $APP "$BACKUP/failed"
    sudo cp -a "$BACKUP/Charger" $APP
    if [ -f "$BACKUP/charger.service" ]; then sudo cp -a "$BACKUP/charger.service" $UNIT; fi
    if start_and_check; then echo "The previous version is running again."; else echo "ERROR: The previous version does not work either. Please check the charger."; fi
fi
exit 1
