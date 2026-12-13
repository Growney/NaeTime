# FPVGate simulator

A pretend FPVGate for testing NaeTime without the hardware. It serves the RotorHazard interface of FPVGate firmware 1.9.0 and later. NaeTime uses only that interface:

| Endpoint | What it does |
|---|---|
| `GET /api/rh/info` | Returns the firmware version, the frequency range, and each node's frequency, Enter At and Exit At. |
| `GET /api/rh/clock` | Returns `{"us": ...}`, the gate's clock. A request also links the gate: passes are only sent while the clock has been asked for in the last 15 s. |
| `POST /api/rh/node` | Takes `{"node","frequency","enter","exit"}`. Fields left out keep their values. The response is the stored node. The body must be sent as exactly `application/json`, as the real gate's JSON handler requires. Anything else gets 404. |
| `GET /api/rh/events` | A server-sent event stream with `rhRssi` 20 times a second and `rhPass` for each pass. It needs `Accept: text/event-stream`, or it returns 404. Lines end in CRLF, as on the gate. |

Each node has a pilot who flies through every `LapMinSeconds` to `LapMaxSeconds`. RSSI is a noisy floor of about 45 with a bump peaking between 140 and 215 at each fly-through. Passes are detected the way the firmware does it. A pass starts when RSSI rises above Enter At. It ends once RSSI has stayed below Exit At for 300 ms. It is timed at the peak. Tuning therefore changes what is detected. For example, an Enter At above the peak misses laps.

## Running

```
dotnet run --project NaeTime.Hardware.FPVGate.Simulator
```

The simulator listens on `http://localhost:5080`. In NaeTime, add an FPVGate with host `localhost` and port `5080`.

Options (in `appsettings.json` or on the command line):

```
dotnet run --project NaeTime.Hardware.FPVGate.Simulator -- --urls http://0.0.0.0:5081 --Gate:Nodes=8 --Gate:LapMinSeconds=5 --Gate:LapMaxSeconds=10
```

- `Gate:Nodes`: 1 (the default) simulates the single receiver (RX5808) gate. 2 to 8 simulate the multi-pilot (C5) gate. The C5 gate also sends `raw`, `us` and peak ages with RSSI, sends `rawPeak` with passes, and turns a node off when its frequency is set to 0. The single receiver gate ignores 0.
- `--urls`: where to listen. Use `0.0.0.0` to reach it from another machine. Run several copies on different ports to simulate several gates.

Extras that the real gate doesn't have:

- `GET /`: shows the state (nodes, whether linked, open streams).
- `POST /sim/flyby?node=0`: has that node's pilot fly through now (nodes are numbered from 0).
