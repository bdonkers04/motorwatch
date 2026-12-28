# MotorWatch

[![Tests](https://github.com/bdonkers04/motorwatch/actions/workflows/test.yml/badge.svg)](https://github.com/bdonkers04/motorwatch/actions/workflows/test.yml)

MotorWatch monitors three-phase motors and flags electrical faults as they happen. Motors send their phase currents and winding temperature over MQTT. A C# service stores the readings in SQL Server, checks them against each motor's nameplate limits, and shows the results on a live dashboard.

![MotorWatch dashboard](docs/dashboard.png)

I was a Red Seal electrician before I became a software developer, and this project brings the two together. The motors here are simulated, so you can see every kind of fault without any hardware.

## Faults it finds

| Fault | When it's raised |
|---|---|
| Overload | The highest phase is above rated current × service factor |
| Phase loss | A phase is under 10% of the highest phase while the motor is running |
| Phase imbalance | A phase is more than 10% away from the average current |
| High temperature | The windings are above the motor's limit |
| Offline | No readings for more than 15 seconds |

The first four must show in five readings in a row before an alert opens, and be gone for five in a row before it closes. One odd reading can't raise an alert, and a borderline motor can't make one flicker.

These limits are reasonable starting points for a demo. A real motor needs settings from its nameplate and manufacturer. MotorWatch only watches, and it doesn't replace overload protection.

## Run it

You need [Docker](https://docs.docker.com/get-started/get-docker/).

```bash
git clone https://github.com/bdonkers04/motorwatch.git
cd motorwatch
docker compose up --build
```

Open <http://localhost:8080>. SQL Server takes up to a minute to start the first time. The simulator then repeats a four-minute script:

| Time | What happens |
|---|---|
| 0:20 | The conveyor is overloaded |
| 1:00 | The pump loses a phase, and its other two phases overload |
| 1:30 | The compressor's phases become unbalanced |
| 2:30 | The fan's cooling is blocked, and it overheats |
| 3:20 | The conveyor stops reporting |

## How it works

```mermaid
flowchart LR
    M[Simulated motors] -- MQTT --> B[Mosquitto broker]
    B -- MQTT --> S[MotorWatch service]
    S --> D[(SQL Server)]
    D --> A[Dashboard API]
    A --> W[Web dashboard]
```

- **`MqttListener`** receives messages and reconnects when the connection drops.
- **`ReadingMessage`** turns a message into a reading and rejects bad data.
- **`FaultDetector`** holds the electrical rules. It has no database or network code, so every rule is easy to test.
- **`ReadingProcessor`** saves a reading, then opens or closes alerts.
- **`MotorRepository`** holds the SQL, which is written by hand and run with Dapper.
- **`MaintenanceWorker`** finds motors that have gone quiet and deletes readings after seven days.

### Problems worth solving

| Problem | Approach |
|---|---|
| MQTT can deliver the same message twice | Motor and time are the primary key, so a repeat is ignored |
| The database goes down | A message is only acknowledged once it's saved, and the service keeps retrying |
| The service restarts | The broker holds its messages for up to an hour |
| Two alerts could open for one fault | A filtered unique index allows one open alert per motor and fault |
| Charts would need thousands of rows | SQL Server averages readings into five-second steps with `DATE_BUCKET` |
| A device sends bad data | It's logged and skipped, so it can't block good readings |

## Message format

Publish to `motorwatch/{motorId}/readings`:

```json
{
  "recordedAt": "2026-01-01T12:00:00Z",
  "ampsA": 25.6,
  "ampsB": 25.4,
  "ampsC": 25.7,
  "temperatureC": 71.5
}
```

## Test it

```bash
dotnet test
```

The fault rules, message checks and simulator run anywhere. The database and end-to-end tests need SQL Server 2022, and are skipped unless you point them at one:

```bash
export MOTORWATCH_TEST_SQL="Server=localhost;User Id=sa;Password=...;TrustServerCertificate=true"
```

GitHub Actions runs all of them on every push. It also starts the full Docker setup and waits for a fault to reach the dashboard.

## Limits

This is a demo, so the broker accepts anyone and the dashboard has no sign-in. Docker only opens the dashboard, and only to your own computer. A real installation would need device logins and encryption.

## Next steps

- Add and edit motors from the dashboard
- Send an email or text when a fault starts
- Read a real motor through a current sensor and a microcontroller
