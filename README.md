# EasyWT

EasyWT is a withholding tax portal for finance teams in the Philippines. It collects the BIR Form 2307 certificates that customers send, reads and checks them, takes them through approval, and prepares the SAWT file for the BIR.

![The EasyWT dashboard, with counters, certificates per month and what is waiting at each approval level](docs/images/dashboard.png)

*All pictures show made-up data.*

## Why it exists

When a customer pays an invoice, it may hold back part of the payment as creditable withholding tax (CWT) and send a BIR Form 2307 as proof. The seller can deduct that tax from its own income tax, but only with a correct certificate to support it.

That means a lot of paper: hundreds of certificates a month, each with TINs, tax codes and amounts to check, approve, report and match with the accounting system. EasyWT brings that work together in one place.

| The work | How EasyWT helps |
|---|---|
| Typing data from scans | AI reads each certificate and its support form. A person checks every certificate |
| Finding mistakes | 19 checks run on every certificate and explain what is wrong |
| Getting approvals | Three levels, each with its own list of what is waiting |
| Preparing the SAWT | The file is made from fully approved certificates only |
| Matching with Oracle | The Oracle report is compared with the support forms, to show what is missing or different |
| Answering "where is it now?" | A dashboard, reports, a full history, and an assistant in Microsoft Teams |

## How it works

```mermaid
flowchart LR
    A["1. Upload<br>the scan"] --> B["2. AI reads,<br>rules check"]
    B --> C["3. Tax User<br>reviews"]
    C --> D["4. Three<br>approvals"]
    D --> E["5. SAWT file<br>for the BIR"]
```

The three approvals are Tax Approver, then Tax Sr. Manager, then Controller. The Oracle reconciliation is separate: it can run at any time and does not wait for the approvals.

A certificate can be sent back at any level, always with a reason. After it is corrected, it starts again at the Tax Approver.

Each certificate gets one of three results:

| Result | Meaning | What happens |
|---|---|---|
| **Valid** | All checks passed | Can be approved, also in bulk |
| **Provisional** | A name, address, TIN or signatory detail does not match or is missing | Opened and approved one by one, with a reason |
| **Invalid** | The period, tax code or amounts are wrong, or it is a duplicate | Cannot be approved until it is corrected |

## A look inside

**Approvals** lists the certificates with their amounts, result and stage.

![The list of certificates, marked Valid, Provisional or Invalid](docs/images/approvals.png)

**Review** shows the scan beside the checks, so nobody has to switch between windows.

![A scanned certificate on the left and its checks on the right](docs/images/review-scan.png)

**Support forms** list the invoices behind a certificate. EasyWT points out anything that does not add up.

![A support form with a warning that its total and the payor's TIN do not match](docs/images/review-support-form.png)

## Who uses it

| Role | What they do |
|---|---|
| Tax User | Uploads scans, reviews and corrects what the AI read, prepares the SAWT |
| Tax Approver, Tax Sr. Manager, Controller | Approve or reject, in that order |
| AR/AP | Asks customers for corrected certificates and runs the Oracle reconciliation |
| Admin | Looks after the lists, settings and notifications |

## Safeguards

- Nobody can approve a certificate they uploaded or edited, or approve the same one at two levels.
- The rules are enforced in the database, so no screen, flow or assistant can go around them.
- The assistant answers questions and prepares reports. It cannot approve, reject or change a certificate.
- Every step is kept in the certificate's history, with the person, the time and any reason.

## Built with

| Part | Used for |
|---|---|
| Power Apps | The app |
| Dataverse | Data, roles and business rules |
| Copilot Studio | Reading the scans, and the assistant in Teams |
| Power Automate | Intake, files and the daily summary email |
| SharePoint | Scans and exported files |

## Status

EasyWT is still in development and testing. It is not in production.

| Stage | State |
|---|---|
| 1. Clickable prototype | Approved |
| 2. Rules and tests | Approved |
| 3. Dataverse solution | Approved |
| 4. Reading the scans | Works with made-up scans. Real support form layouts are not tested yet |
| 5. App and flows | Approved. Three-level approval with separate people and the SAWT download are not tested yet |
| 6. Assistant | Approved. Not shared with other people yet |
| 7. Deployment guide and acceptance tests | Approved. Not installed in a second environment yet |

## More information

| For | Read |
|---|---|
| Rules, decisions and open questions | [Decisions](docs/decisions.md) |
| Installing EasyWT | [Deployment guide](docs/deployment.md) |
| Reading the scans | [AI prompts](docs/ai-model.md) |
| The app, flows, database and assistant | [App](docs/canvas-app.md), [flows](docs/flows.md), [Dataverse](docs/dataverse.md), [assistant](docs/agent.md) |
| Developers | [Tests, build and prototype](docs/development.md) |
