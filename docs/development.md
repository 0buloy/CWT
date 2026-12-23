# Working on EasyWT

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

## Make the UAT pack

```bash
python3 uat/build.py <folder> <date>
```

It makes the test script, the made-up scans and the reference lists.
