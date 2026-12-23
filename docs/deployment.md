# Deployment guide

How to move EasyWT from the development environment to UAT, and then to production. Do the same steps in both, so that UAT is also the rehearsal.

**Tried so far:** EasyWT runs in one development environment. Its managed package (1.4.0.0, December 22, 2026) contains the app, the 11 flows and the assistant, has no missing parts, and carries no setting values. Importing that package into a second environment has **not** been tried yet. Plan half a day more for the first time.

## 1. Settle these first

Go-live cannot happen without the items marked Yes.

| # | Item | Who | Blocks go-live |
|---|---|---|---|
| 1 | Answers to the open items in [decisions.md](decisions.md). Items 1 to 4 and 7 to 10 change figures or the filed file | Tax team | Yes |
| 2 | One quarterly SAWT file that BIR accepted, to compare with | Tax team | Yes |
| 3 | Final lists: companies, branches with TIN and address, payors, ATC codes with official wording | Tax team | Yes |
| 4 | 50 real 2307 scans to test the reading, and at least 5 support forms per layout to train their model | Tax team | Yes |
| 5 | Licenses and credits, see section 2 | IT | Yes |
| 6 | Data policy that allows the three connectors, see section 3 | IT | Yes |
| 7 | One real Oracle CWT report | AR/AP | Yes |
| 8 | Permission to use the AI reading and the assistant with tax data. The prompt may process data outside the region | Data protection officer | Yes |
| 9 | Whether Teams allows Power Platform apps | IT | Only the assistant |

Keep real certificates in Watsons' own tenant. Never load them in a development environment.

## 2. Licenses and credits

Check the terms with your Microsoft partner; prices and rights change.

| Need | For | How much |
|---|---|---|
| Power Apps Premium, or another plan that covers apps on Dataverse | Every person who opens EasyWT. Microsoft 365 licenses do not cover it | One each |
| Power Automate rights for scheduled and automated flows on Dataverse | The service account | One |
| Copilot Credits for reading scans | The 2307 prompt and AI Builder. Microsoft [no longer gives AI Builder credits with new premium licenses](https://learn.microsoft.com/en-us/ai-builder/endofaibcredits) since November 1, 2026 | About 6 per certificate in our tests, and [8 a page](https://learn.microsoft.com/en-us/ai-builder/message-management) for support forms. With the 700 certificates a month in the FDS and a one-page support form each: about 9,800 a month |
| Copilot Credits for the assistant | Every question | Our tests used 1 to 6 for most questions. Microsoft estimates 100 to 300 for a light task. Set a monthly limit |
| Copilot Studio user license | The person who publishes the assistant | One |

If credits run out, scans are no longer read and show as Failed on Intake. Set a warning in the Power Platform admin center.

## 3. Prepare the environment (IT)

- [ ] Create a **UAT** environment (sandbox) and a **production** environment, both with Dataverse, in the region where tax data may be stored.
- [ ] Turn on **auditing** for the environment, and set how long logs are kept.
- [ ] In the data policy, put **Microsoft Dataverse**, **SharePoint** and **Office 365 Outlook** in the same group. If they are in different groups, the flows are switched off.
- [ ] Check in the Microsoft 365 admin center that the assistant's model provider is allowed. It is set to Claude Sonnet 4.6, which Copilot Studio retires on February 1, 2027: **choose a newer model in development before you package.**
- [ ] Create a **service account**, for example `svc-easywt`, with a mailbox. Give it **Basic User** and **EasyWT Service** after the import. Nobody signs in with it for daily work.
- [ ] Create one Entra security group for each role, and one for all EasyWT users.
- [ ] Limit **System Administrator** to as few people as possible. That role can change certificates outside EasyWT.
- [ ] Create the SharePoint site with the libraries and folders in [flows.md](flows.md). Only people who may see **every** certificate get access to EasyWT Files.

## 4. Package the release (developer)

The app was added to the EasyWT solution on December 22, 2026, so the package now includes it.

For each release:

- [ ] Set `ReadingOn = true` in `canvas/build.py`, load it into the app, save and publish. Do this only when the target environment will have the 2307 prompt; otherwise uploaded scans wait without being read and no one is told.
- [ ] Raise `VERSION` in `solution/build.py`. Run all tests in the README, then build and import into development.
- [ ] Export the managed package:

  ```bash
  pac solution export --name EasyWT --managed --path EasyWT_managed.zip --environment <development address>
  ```

- [ ] Export again without `--managed`, as the source copy. A managed solution cannot be exported again.
- [ ] Check that the zip has a `CanvasApps` folder.
- [ ] Do not add the zips to the code repository: the app file inside holds the address of the development environment. The app uses the environment it is imported into, so confirm that in the quick check in section 10.
- [ ] Keep the zip with its version number. You need it to go back.

## 5. Import (IT with the developer)

- [ ] For an update: make a **manual backup** of the environment first. Backups are kept for seven days unless you extend it.
- [ ] Sign in as the person who will own the flows, preferably the service account with System Administrator **for the import only**.
- [ ] **Solutions > Import solution**, choose the managed zip.
- [ ] Connect the three connections: **EasyWT Dataverse**, **EasyWT SharePoint** and **EasyWT Outlook**, all as the service account.
- [ ] Fill in the settings:

| Setting | Where to find it |
|---|---|
| EasyWT environment address | Address of **this** environment, without a slash at the end |
| EasyWT scan site, scan library, folders | [ai-model.md](ai-model.md) |
| EasyWT files folder, archive folder | [flows.md](flows.md) |
| EasyWT 2307 model, support form model | After section 8. Leave them empty until then |

## 6. Load the lists

- [ ] Load in this order: companies, branches, payors, ATC codes, date rules, settings. See step 5 in [dataverse.md](dataverse.md).
- [ ] Have the Tax team compare the loaded rates, TINs and date rules with their own list, line by line. EasyWT judges every certificate by them.

For UAT, use the made-up lists in the UAT pack instead.

## 7. People and access

- [ ] Give each role's Entra group the **Basic User** role and one EasyWT role. The roles are listed in [dataverse.md](dataverse.md).
- [ ] Nobody holds two approver roles, or Tax User together with an approver role. EasyWT refuses the approval anyway, but work would get stuck.
- [ ] Share the **EasyWT app** with the group for all users, as User and not as Co-owner.
- [ ] Share these flows with the same group as **run-only** users, with SharePoint set to **Provided by run-only user**: EasyWT Read file, EasyWT Save file, EasyWT Get scan. Sharing the app does not share its flows.
- [ ] In SharePoint, let uploaders add files to EasyWT Scans.
- [ ] In the app, an Admin adds people on **Users**, so they get the daily email.

## 8. AI models

- [ ] Set up the 2307 prompt as described in [ai-model.md](ai-model.md). Put its id in the setting **EasyWT 2307 model**.
- [ ] Train the support form model in the environment where the training scans may be kept.
- [ ] To use a UAT model in production, add it to its own solution and move that. A [moved model cannot be trained further](https://learn.microsoft.com/en-us/ai-builder/distribute-model): improve it where it was trained, and move it again.
- [ ] Put the id of the published model in the setting **EasyWT support form model**.

## 9. Turn on

- [ ] Turn on the flows in this order: Read file, Save file, Get scan, the four Agent flows, the two Intake flows, Daily summary, Quarterly archive.
- [ ] Set up the assistant in Teams with steps 3 to 5 in [agent.md](agent.md). Share it with the group for all users, for chat only. Set its monthly credit limit.
- [ ] Ask it one question as a second person. This has only been tried by the owner so far. If it cannot run its tools for them, share the four Agent flows with the group as run-only users too.

## 10. Quick check after every import

About 15 minutes. Use a made-up certificate in UAT. In production, use the first real one.

1. Open the app as a Tax User. The name, role and seven menu items show.
2. Upload one scan. It becomes Ready with a control number within a few minutes.
3. Open it. The scan shows beside the checks, and the payee, payor and amounts are right.
4. As the uploader, look for Approve. It is not there.
5. As Approver 1, approve it. It moves to the Tax Sr. Manager.
6. Export Valid and provisional to Excel and open the file.
7. Ask the assistant "What is waiting for me?" and compare the answer with Approvals.
8. In Power Automate, check that no EasyWT flow has failed.

If a step fails, stop and see section 13.

## 11. UAT

- [ ] Make the test pack. The date is the first day testers will upload:

  ```bash
  python3 uat/build.py "EasyWT UAT pack" 2027-01-11
  ```

- [ ] It holds the test script (Excel), 14 certificates, 4 support forms, 2 Oracle reports and the matching lists. The **Start here** sheet explains the rest.
- [ ] The expected results are checked automatically against the real EasyWT code by `UatPackTests`, for scan dates in every quarter rule.
- [ ] Go to production only when all tests have passed and the Sign-off sheet is complete.

## 12. Go live

- [ ] Choose a start date just after a quarter was filed, so no quarter is split between the old and the new way.
- [ ] Decide what happens to certificates already in the old process. EasyWT gives each a new control number and uses the day it is scanned in EasyWT to choose the quarter.
- [ ] For the first quarter, keep the old process beside EasyWT and compare the SAWT files before filing.
- [ ] In the first two weeks, look at Intake every day for Failed files, and compare 10 certificates a day with their scans.
- [ ] After the first quarterly archive, check that the copies are there. It runs on the 5th of January, April, July and October.

| Look after | How often | Who |
|---|---|---|
| Failed files on Intake | Daily | Admin |
| Failed flows in Power Automate | Weekly | IT |
| Copilot Credits used | Monthly | IT |
| Who holds which role | Quarterly | IT and Tax |
| Rates, ATC codes and date rules | When BIR changes them | Tax team |
| Password or sign-in of the service account | Before it expires. All flows stop if it does | IT |

## 13. If something goes wrong

- **Stop new work first:** turn off the two Intake flows. Scans stay in SharePoint. After you turn them on again, check that every scan in the folder also shows on Intake, and upload the missing ones again.
- **A flow fails with 401:** its connection has expired or belongs to someone who left. Connect it again as the service account.
- **The assistant fails but the app works:** switch the assistant off in Teams. Nothing in EasyWT depends on it.
- **A new version is wrong:** correct it in development and import a higher version. An older package cannot replace a newer one.
- **Data is damaged:** restore the backup from section 5. Everything entered after it is lost, so first export the certificates completed since then. Restoring affects the whole environment: ask IT and the Tax team before you do it.
- **A SAWT file was wrong:** correct the cause and run the report again. It becomes a new version, and the old one stays in the register.

Never repair certificates directly in the Dataverse tables. It skips the checks and the history.
