#!/usr/bin/env bash
# Deploys the comms board code to an ESP32.
# Usage: ./deploycomms.sh <port>   e.g. ./deploycomms.sh COM5
set -e

if [ -z "$1" ]; then
    echo "Usage: $0 <port>   (e.g. $0 COM5 - run 'mpremote devs' to list ports)"
    exit 1
fi

cd "$(dirname "$0")/comms_board"
mpremote connect "$1" cp *.py : + cp -r devices : + reset


