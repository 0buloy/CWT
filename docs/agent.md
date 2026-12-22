# EasyWT Assistant

The assistant answers status questions, explains failed checks and prepares Excel reports. It runs on the GitHub Copilot harness in Copilot Studio, which Microsoft now calls the Microsoft Copilot harness. People chat with it on the **Ask AI** screen.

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
| Chat component | `chat/` |
| Lookups and "how to fix" texts | `src/plugins/AgentApis.cs` |

## Set up

1. Import the solution. The assistant arrives as an unpublished draft.
2. In the Power Platform admin center, open the environment and go to **Settings > Product > Features**. Turn on **Power Apps component framework for canvas apps**.
3. Connect the **EasyWT Dataverse** and **EasyWT SharePoint** connection references, then turn on the four **EasyWT Agent** flows.
4. In Microsoft Entra, create an app registration for this organization only:
   - Platform **Single-page application**, with redirect addresses `https://apps.powerapps.com`, `https://runtime-app.powerplatform.com` and, to test in Studio, the `https://authoring....powerapps.com` address Studio uses.
   - Delegated permission **Power Platform API > CopilotStudio.Copilots.Invoke**, with admin consent. No secret is needed.
5. Publish the assistant in Copilot Studio and share it with the EasyWT users.
6. Add three rows to the **Settings** table. None is a secret.

   | Name | Value |
   |---|---|
   | AssistantClientId | Application (client) ID |
   | AssistantTenantId | Directory (tenant) ID |
   | AssistantEnvironmentId | Power Platform environment ID |

7. The first time someone asks a question, the assistant may ask them to connect their own Dataverse and SharePoint accounts. This happens once per person.

## Cost

This harness uses Copilot Credits for building, testing and every question, also for people with a Microsoft 365 Copilot license. Microsoft estimates 100 to 300 credits for a light task. Opening the Ask AI screen costs nothing: the conversation starts with the first question. Set a monthly limit for the agent in the Power Platform admin center under **Licensing > Copilot Studio**, with **Stop usage** on.

## Tests

```bash
dotnet test tests/EasyWT.Plugins.Tests
python3 tests/flows_test.py
cd chat && npm ci && npm test
```

The chat test opens the component in a browser with a made-up assistant. It needs Playwright with Chromium.
