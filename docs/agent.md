# EasyWT Assistant

The assistant answers status questions, explains failed checks and prepares Excel reports. It runs on the GitHub Copilot harness in Copilot Studio, which Microsoft now calls the Microsoft Copilot harness. People chat with it in Microsoft Teams. The **Ask AI** screen in the app opens that chat.

It cannot approve, reject, return, correct, upload or pair, and it cannot create a SAWT file. This does not depend on its instructions: it has four tools, and none of them can change a certificate. `solution/build.py` stops if a tool calls any other action.

## Tools

| Tool | Dataverse actions | Returns |
|---|---|---|
| Get overview | `ewt_GetMyAccess`, `ewt_GetDashboard` | Today's date, your roles, counts for a year |
| Find certificates | `ewt_FindCertificates` | Full count, total tax, and up to 20 certificates |
| Explain certificate | `ewt_ExplainCertificate` | Status, next step, failed checks with fixes, history |
| Prepare report | `ewt_ExportReport` | Link to the Excel file in SharePoint and its number of rows |

- Each tool is a flow that runs with the connections of the person asking. Dataverse checks that person's EasyWT role again.
- The two new actions never return a TIN, address or signatory. The report tool never passes the rows to the assistant.
- Web search, code, memory and helper agents are off.
- Text from scanned documents is treated as data. If someone hides an instruction in a customer name, there is still no tool that could act on it.

## Where things are

| Part | Source |
|---|---|
| Instructions | `agent/instructions.md` |
| Tools, starter questions, model | `solution/build.py` |
| Lookups and "how to fix" texts | `src/plugins/AgentApis.cs` |

## Set up

1. Import the solution. Importing with "publish all customizations" also publishes the assistant, but only its owner can open it until you share it.
2. Connect the **EasyWT Dataverse** and **EasyWT SharePoint** connection references, then turn on the four **EasyWT Agent** flows.
3. In Copilot Studio, publish the assistant after each change, share it with the EasyWT users and add the **Teams** channel.
4. In the **Settings** table, add a row named `AssistantUrl` with the link that opens the assistant in Teams. The Ask AI screen uses it.
5. The first time someone asks a question, the assistant may ask them to connect their own Dataverse and SharePoint accounts. This happens once per person.

## Open problem

The assistant finds and calls its tools, but Copilot Studio does not yet pass the asking person's Dataverse connection to them, so each tool answers with an error. With the linked connection used directly, the answers were correct. That is not an option for release: everyone would then read data with the rights of the connection's owner. Do not share the assistant until this is solved.

## Cost

This harness uses Copilot Credits for building, testing and every question, also for people with a Microsoft 365 Copilot license. Microsoft estimates 100 to 300 credits for a light task. Our first test questions used 1 to 6 credits each. Set a monthly limit for the agent in the Power Platform admin center under **Licensing > Copilot Studio**, with **Stop usage** on.

## Tests

```bash
dotnet test tests/EasyWT.Plugins.Tests
python3 tests/flows_test.py
```
