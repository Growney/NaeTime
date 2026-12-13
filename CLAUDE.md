# NaeTime – project guide for Claude

The repo contains many old and experimental projects. Unless the user says otherwise, the **active** projects are:

## Frontend / backend (.NET)
- `NaeTime.Client.BlazorWebApp/` – the Blazor Web App that is both the frontend and the backend.
  - Server project: `NaeTime.Client.BlazorWebApp/NaeTime.Client.BlazorWebApp/`
  - Client (WASM) project: `NaeTime.Client.BlazorWebApp/NaeTime.Client.BlazorWebApp.Client/`
- Ignore the other client projects (`NaeTime.Client.BlazorServer`, `NaeTime.Client.BlazorWasm`, `NaeTime.Client.MAUI`, `NaeTime.Client.WEBAPI`, etc.) unless asked.

## Node firmware (ESP32), under `NaeTime.Node.MicroPython.Esp32/`
- **Comms board:** `comms_board_arduino/` – C++ / PlatformIO, Arduino framework only (no ESP-IDF). See its `README.md`.
  - The old MicroPython `comms_board/` folder is superseded; don't edit it.
- **UI board:** `ui_board/` – MicroPython firmware (display, d-pad, menu, UART link to the comms board). Deploy with `deployui.sh`.
- Ignore the other node projects (`NaeTime.Node.Esp32`, `NaeTime.Node.Receiver.MicroPython.PiPico`, `NaeTime Receiver`, etc.) unless asked.

# Nae Time Online

- `NaeTime.Online.Web/` A public facing site that results and sessions are synced with.
- Nae time client is intended to run the race on locally in the field. It syncs to NaeTime online which is a event scheduling and results viewing platform.
- The sync should be kept up to date when making changes.

The idea is that both applications will provide functionality without the others. Online should provide event scheduling and sign up, as well as club management. 

The client provides timing and marshalling on the ground at the event.