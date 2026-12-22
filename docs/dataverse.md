# Dataverse solution

Everything that changes a certificate goes through a server-side action (a Custom API). The app, flows and agent call these actions, so none of them can skip a rule.

The solution imports and publishes in a development environment. `tests/EasyWT.LiveCheck` loads the reference data and checks the actions there. It uses made-up data, refuses to run in production, and gives the signed-in user every EasyWT role in that environment.

## Import it into a development environment

1. In [make.powerapps.com](https://make.powerapps.com), pick the development environment, then Solutions > Import solution and choose `EasyWT.zip`.
2. If the import fails, download the log. It names the component to fix.
3. Select Publish all customizations.
4. Turn on auditing for the environment, otherwise the tables' audit setting does nothing.
5. Load the files in `data/` in this order: companies, branches, payors, ATC codes, date rules, settings. Open the table, then Import > Import data from Excel or CSV.
   - Files ending in `.sample.csv` show the columns only. Replace their content with your real lists, and keep those files outside this repository.
6. Give test users **Basic User** plus one EasyWT role. In production, assign roles to Entra group teams.
7. Create an application user for the flows with Basic User and **EasyWT Service**. People should not hold that role.

Each document's uploader must be a Dataverse user whose primary email matches the address sent by the flow.

## Roles

| Role | Can do |
|---|---|
| EasyWT Tax User | Correct and submit certificates, return them to AR/AP, pair support forms, SAWT, recon |
| EasyWT AR/AP | Send a returned certificate back to the Tax User, recon |
| EasyWT Approver 1, 2, 3 | Approve or reject at their own level, SAWT |
| EasyWT Admin | Maintain companies, branches, payors, ATC codes, date rules, settings and user profiles; SAWT |
| EasyWT Super Admin | View only |
| EasyWT Service | Used by the flows: register files, save readings, load Oracle lines |

All roles can read every EasyWT table, so a user can see all companies' certificates. No EasyWT role can edit certificates, history, SAWT runs or recon results directly. A Dataverse **System Administrator** still can, as on any table, so limit who holds that role and keep auditing on.

## Actions

| Action | Who | Purpose |
|---|---|---|
| `ewt_RegisterDocument` | Service | Record a file, detect a repeated file, issue the control number |
| `ewt_SaveExtraction` | Service | Store and check the AI reading, then route it |
| `ewt_SaveSupportForm` | Service | Store a support form |
| `ewt_GetFileHash` | Service | Hash a file for the duplicate check |
| `ewt_SaveReading` | Service | Interpret and save the raw AI Builder result |
| `ewt_ReportFailure` | Service | Show a failed file on the Intake screen |
| `ewt_GetMyAccess` | Anyone | List the caller's own EasyWT roles, so the app shows the right buttons |
| `ewt_GetDashboard` | Any EasyWT role | Counts for a year, and what is waiting now |
| `ewt_ImportOracleReport` | Tax User, AR/AP | Read the Oracle Excel report and reconcile it |
| `ewt_ExportReport` | Any EasyWT role | Build a report as an Excel file, up to one year |
| `ewt_GetDailySummary` | Service | List the daily summary emails to send |
| `ewt_PairSupportForm` | Tax User | Link a support form to its 2307 |
| `ewt_SaveCorrection` | Tax User | Save a correction and optionally submit it |
| `ewt_Approve` | Approver at that level | Approve one, or several Valid ones |
| `ewt_Reject` | Approver at that level | Reject with a reason |
| `ewt_ReturnToArAp` | Tax User | Send from review to AR/AP |
| `ewt_SendToTaxUser` | AR/AP | Send back to the Tax User |
| `ewt_GenerateSawt` | Tax User, approvers, Admin | Create the next SAWT version |
| `ewt_RunRecon` | Tax User, AR/AP, Service | Compare an Oracle batch with support forms |

Each action runs in one transaction: if any part fails, nothing is saved.

In the first import of a month, two files registered at the same moment can compete for the first number. One fails and nothing is saved for it. The intake flow then tries again.

## Tables

| Group | Tables |
|---|---|
| Certificates | Certificate, Income line, Validation result, Approval history, Support form, Support line |
| Intake | Intake file, Number series |
| Reports and recon | SAWT run, SAWT run line, Recon batch, Oracle line, Recon result, Saved report |
| Reference | Company, Branch, Payor, ATC code, Date rule, Setting, User profile |

Columns are defined once, in `solution/build.py`. The script stops if the C# code uses a name that is not there.

## Changing the solution

Edit `solution/build.py`, rebuild and import. Importing over a changed environment replaces changes made there to the same component, such as a flow edited in the designer, so export those first. Once people start designing forms or flows in the tenant, export from there and stop using the script.

`src/plugins/EasyWT.snk` gives the plug-in a fixed identity so updates replace the old version. It grants no access to anything.
