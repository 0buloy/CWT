# EasyWT

Creditable Withholding Tax (CWT) portal on Power Platform: a canvas app, Dataverse, Power Automate, and Copilot Studio (two prompts and an agent). It captures BIR Form 2307 certificates, checks and approves them, produces the SAWT DAT file and reconciles against Oracle.

## Status

| Stage | State |
|---|---|
| 1. Clickable UI prototype | Approved |
| 2. Rules library and tests | Approved |
| 3. Dataverse solution | Approved. Three-level approval still needs test accounts |
| 4. Reading the scans and intake flow | Copilot Studio prompts read 2307s and support forms. Seven made-up 2307s and three made-up support forms went through the app and flows with the expected results. Real support form layouts are not tested yet |
| 5. Canvas app and remaining flows | Approved. Three-level approval and SAWT download still need test accounts |
| 6. Copilot Studio agent | Approved. The assistant works in Teams for its owner. It is not shared with others yet |
| 7. Deployment guide and UAT script | Approved. The package has not been imported into a second environment yet |

## Try the prototype

Open `prototype/index.html` in a browser. All data is made up and resets on reload. Use "Viewing as" to switch role.

## Run the tests

Needs the .NET 10 SDK and Python 3.

```bash
dotnet test tests/EasyWT.Rules.Tests
dotnet test tests/EasyWT.Plugins.Tests
python3 tests/flows_test.py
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
- [Reading the scans and the intake flows](docs/ai-model.md)
- [All flows and how to set them up](docs/flows.md)
- [Canvas app](docs/canvas-app.md)
- [Assistant: tools, setup and cost](docs/agent.md)
- [Deployment guide](docs/deployment.md)
- UAT pack: `python3 uat/build.py <folder> <date>` makes the test script, scans and lists
