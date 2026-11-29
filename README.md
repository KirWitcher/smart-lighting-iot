# SmartLightingIoT

Full research prototype for intelligent indoor lighting control based on IoT sensor data. This repository preserves the complete version before a separate, smaller presentation edition is developed.

## Download and run

Download **SmartLightingIoT-Full-1.0.0-Windows.zip** from [Releases](https://github.com/KirWitcher/smart-lighting-iot/releases). Extract the whole archive and double-click `Start.cmd`. Open http://localhost:5080 if the browser does not open automatically.

The Windows x64 package is self-contained: no .NET installation, cloud account, paid API, or Internet connection is required to run it. Keep the complete `release` folder; the EXE alone is not sufficient.

On the first launch, two accounts (`admin` and `user`) receive randomly generated passwords. Read them in `release/data/FIRST-RUN-ACCOUNTS.txt`. Password hashes are stored in SQLite. Each fresh installation generates its own credentials. Never publish the `data` folder.

## Features

- Three independent lighting zones, each with its own target, algorithm, manual override, two simulated sensors, and simulated luminaire.
- Threshold control with hysteresis, incremental proportional correction, and fuzzy Mamdani inference.
- Sensor validation, freshness checks, event deduplication, occupancy delay, and degraded operation.
- Requested brightness and acknowledged brightness tracked separately, with simulated ACK, reject, and timeout responses.
- SQLite persistence through Entity Framework Core, cookie authentication, and server-side role checks.
- Observation history, decision explanations, time/zone filters, and CSV exports.
- Reproducible S1-S4 experiments with five seeds per scenario, metric tables, and brightness traces.

The application interface and source comments are Ukrainian. Repository documentation is English; the existing Russian presentation guide is also included.

![Lighting dashboard](docs/screenshots/02-overview.png)

## Documentation

- [Architecture and algorithms](docs/ARCHITECTURE.md)
- [Validation evidence and limitations](docs/VALIDATION.md)
- [Russian presentation guide with screenshots (PDF)](docs/SmartLightingIoT_Podgotovka_k_prezentatsii.pdf)
- [Russian startup and demonstration instructions](README_RU.md)
- [Screenshots](docs/screenshots/)

## Build from source

Use .NET 8 SDK. The checked source does not contain SDK downloads, generated binaries, local passwords, session keys, or the working database.

```powershell
dotnet restore SmartLightingIoT/SmartLightingIoT.csproj
dotnet run --project SmartLightingIoT --urls http://localhost:5080
dotnet run --project SmartLightingIoT.Tests -c Release
dotnet publish SmartLightingIoT -c Release -r win-x64 --self-contained true -o release
```

When using `dotnet run`, the default data directory is next to the built application in `bin`, rather than the packaged `release/data` directory. You can override it with `--DataDirectory`.

## Technology

C# / .NET 8, ASP.NET Core, Blazor static server-side rendering for the application page, JavaScript/HTTP API for dynamic interactions, Entity Framework Core, and SQLite. One local server and one database; no microservices or external AI service.

## Scope

This is a simulation and research application. No MQTT/Zigbee or physical-luminaire driver is included. Experiment energy is calculated from a linear lamp model, not measured by an electricity meter. The fuzzy rule set is fixed in source, version 1.0.0. A continuous 60-minute reliability run has not been completed.

The recorded experiments do not establish a universal winner: Mamdani produced fewer large brightness changes than the threshold baseline in the noise scenario, while the proportional strategy achieved lower error in S1 and S2. See the validation notes before interpreting the results.
