import json
import os
import time
import asyncio

CONFIG_FILE = "node_config.json"
TEMP_FILE = CONFIG_FILE + ".tmp"
CONFIG_VERSION = 1


def load():
    """
    Load the persisted configuration dict, or None if nothing valid is stored.

    The temp file is checked as a fallback in case power was lost after the old
    config was removed but before the new one was renamed into place.
    """
    for path in (CONFIG_FILE, TEMP_FILE):
        try:
            with open(path, "r") as f:
                data = json.load(f)
            if isinstance(data, dict) and data.get("version") == CONFIG_VERSION:
                print("Loaded configuration from", path)
                return data
            print("Ignoring configuration in", path, "- unsupported version")
        except OSError:
            pass
        except ValueError as e:
            print("Ignoring corrupt configuration in", path, ":", e)
    return None


def save(data):
    """
    Write the configuration so that a power loss at any point leaves either the
    old or the new configuration readable.
    """
    data["version"] = CONFIG_VERSION
    with open(TEMP_FILE, "w") as f:
        json.dump(data, f)
    try:
        os.remove(CONFIG_FILE)
    except OSError:
        pass
    os.rename(TEMP_FILE, CONFIG_FILE)


class DebouncedSaver:
    """
    Saves the configuration once changes have stopped arriving for delay_ms.
    Keeps flash wear down when thresholds are being tuned rapidly and keeps the
    (blocking) flash write out of the command handling path.
    """

    def __init__(self, snapshot_fn, delay_ms=2000):
        self._snapshot_fn = snapshot_fn
        self._delay_ms = delay_ms
        self._requested_at = time.ticks_ms()
        self._event = asyncio.Event()

    def request_save(self):
        self._requested_at = time.ticks_ms()
        self._event.set()

    async def run(self):
        while True:
            await self._event.wait()
            self._event.clear()

            while True:
                elapsed = time.ticks_diff(time.ticks_ms(), self._requested_at)
                if elapsed >= self._delay_ms:
                    break
                await asyncio.sleep_ms(self._delay_ms - elapsed)

            try:
                save(self._snapshot_fn())
                print("Configuration saved")
            except Exception as e:
                print("Failed to save configuration:", e)
