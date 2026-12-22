# EasyWT

Creditable Withholding Tax (CWT) portal on Power Platform: a canvas app, Dataverse, Power Automate, AI Builder and a Copilot Studio agent. It captures BIR Form 2307 certificates, checks and approves them, produces the SAWT DAT file and reconciles against Oracle.

## Status

| Stage | State |
|---|---|
| 1. Clickable UI prototype | Approved |
| 2. Rules library and tests | Approved |
| 3. Dataverse solution | Approved. Three-level approval still needs test accounts |
| 4. AI Builder model and intake flow | Built. Model training and the first real flow run are pending |
| 5. Canvas app and remaining flows | In progress. Supporting Dataverse actions are built. The screens are approved. The flows are built, but not yet connected to SharePoint or the app, see `docs/flows.md` |
| 6. Copilot Studio agent | Not started |
| 7. Deployment guide and UAT script | Not started |

## Try the prototype

Open `prototype/index.html` in a browser. All data is made up and resets on reload. Use "Viewing as" to switch role.

## Run the tests

Needs the .NET 10 SDK.

```bash
dotnet test tests/EasyWT.Rules.Tests
dotnet test tests/EasyWT.Plugins.Tests
```

## Build the solution

Needs the .NET 10 SDK, Python 3 and the Power Platform CLI (`pac`).

```bash
dotnet build src/plugins -c Release
python3 solution/build.py
pac solution pack --zipfile solution/EasyWT.zip --folder solution/src
python3 solution/build.py verify solution/EasyWT.zip
```

## Documents

- [Decisions, rules and open items](docs/decisions.md)
- [Dataverse solution: import, tables, roles and actions](docs/dataverse.md)
- [AI Builder models and intake flows](docs/ai-model.md)
- [All flows and how to set them up](docs/flows.md)
- [Canvas app](docs/canvas-app.md)
