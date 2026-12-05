#!/usr/bin/env bash
# Removes all .py/.mpy files (and any folders left empty) from an ESP32.
# Other files, such as node_config.json, are left in place.
# Usage: ./cleanboard.sh <port>   e.g. ./cleanboard.sh COM6
set -e

if [ -z "$1" ]; then
    echo "Usage: $0 <port>   (e.g. $0 COM6 - run 'mpremote devs' to list ports)"
    exit 1
fi

mpremote connect "$1" exec "
import os
def wipe(d):
    for entry in os.ilistdir(d):
        name, kind = entry[0], entry[1]
        path = d.rstrip('/') + '/' + name
        if kind == 0x4000:
            wipe(path)
            try:
                os.rmdir(path)
            except OSError:
                pass
        elif name.endswith('.py') or name.endswith('.mpy'):
            os.remove(path)
            print('removed', path)
wipe('/')
" + ls :
