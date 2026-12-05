#!/usr/bin/env bash
# Deploys the UI board code to an ESP32.
# Usage: ./deployui.sh <port>   e.g. ./deployui.sh COM6
set -e

if [ -z "$1" ]; then
    echo "Usage: $0 <port>   (e.g. $0 COM6 - run 'mpremote devs' to list ports)"
    exit 1
fi

cd "$(dirname "$0")/ui_board"
mpremote connect "$1" cp *.py : + reset
