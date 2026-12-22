# AI Builder models and intake flows

Two models read the scans: one for 2307 certificates, one for support forms. The flows pass each raw result to `ewt_SaveReading`, which converts dates and amounts, checks the certificate and routes it.

**Field names must match the lists below exactly.** A name that differs is treated as not read.

## Before you train

- Each page read costs credits: 8 Copilot Credits, unless the environment still has AI Builder credits. Training is free. See [deployment.md](deployment.md).
- Collect at least 5 scans per layout, in PDF, JPG or PNG and under 20 MB. Ten or more per layout, including poor scans, gives better results. TIFF cannot be used for training.
- Different layouts need separate collections, for example the printed BIR form and each payor's own system printout.
- Keep about 50 other scans aside for testing, and never use them for training.
- For a trial without real certificates, make practice scans with `node data/scans/make.js <folder>`. A model trained only on these proves the setup, but will not read real forms well.

## Train the 2307 model

1. In [make.powerapps.com](https://make.powerapps.com), pick the environment, then **AI hub > AI models > Extract custom information from documents > Create custom model**.
2. Choose **Fixed template documents**. It is the only type that reads signatures.
3. Add the fields. Use the **Text** type for all of them, dates and TINs included, because the form prints them in separate boxes. Use **Signature** for the two signatures.

| Field | On the form |
|---|---|
| `PeriodFrom`, `PeriodTo` | 1, For the Period |
| `PayeeTin`, `PayeeName`, `PayeeAddress`, `PayeeZip` | 2, 3, 4, 4A |
| `PayorTin`, `PayorName`, `PayorAddress`, `PayorZip` | 6, 7, 8, 8A |
| `PayorSignature`, `PayorSignatoryName`, `PayorSignatoryTitle`, `PayorSignatoryTin` | Payor signature block |
| `PayeeSignature`, `PayeeSignatoryName`, `PayeeSignatoryTitle`, `PayeeSignatoryTin` | Payee (conforme) signature block |

4. Add one table named `IncomePayments` with columns `Nature`, `Atc`, `Month1`, `Month2`, `Month3`, `Total`, `TaxWithheld`. Tag the income lines only, not the form's total row.
5. Add a collection per layout, upload the scans and tag every field. If a field is empty on a scan, mark it as not in the document.
6. **Train**, then **Quick test** with a scan the model has not seen, then **Publish**.

## Train the support form model

Same steps. Fields: `PayorName`, `PayorTin`. Table `SupportLines` with columns `Reference`, `RefDate`, `TaxBase`, `Vat`, `Cwt`.

## Set up SharePoint

1. Create or choose a site, and add a document library, for example **EasyWT Scans**.
2. In it, create two folders: `2307` and `Support forms`. The other flows need a second library, see [flows.md](flows.md).
3. Each file's creator must be an EasyWT user in Dataverse, because that person may not approve the certificate. If a scanner account adds files, it needs a Dataverse user too, and the rule then only blocks that account.

## Fill in the settings

In **Solutions > EasyWT > Environment variables**:

| Setting | Value |
|---|---|
| EasyWT scan site | Site address, such as `https://yourtenant.sharepoint.com/sites/EasyWT` |
| EasyWT scan library | The library's id: open Library settings and copy the part after `List=` in the address, without `%7B` and `%7D` |
| EasyWT 2307 folder | `/EasyWT Scans/2307` |
| EasyWT support form folder | `/EasyWT Scans/Support forms` |
| EasyWT 2307 model, support form model | The model's id: the last part of the address on its details page |

Then open **Connection references**, connect **EasyWT SharePoint** and **EasyWT Dataverse**, and turn on both flows. The Dataverse connection must use an account with the EasyWT Service role.

## What the flows do

1. A new file starts the flow, which computes its hash and registers it. A repeated file stops here as Duplicate.
2. AI Builder reads it. Only page 1 of a 2307 is read, to save credits.
3. The result is saved. A valid certificate goes to the Tax Approver, a doubtful one to Needs review.
4. If anything fails, the file shows as Failed with the reason. Resubmitting the same flow run keeps the control number.

A support form pairs itself when its file name contains the control number, for example `1226-00001 support.pdf`. Otherwise a Tax User pairs it on the Intake screen.

File contents and readings are hidden from the flow run history, because they hold tax data.

## When a certificate waits for a person

- Any field read with confidence below the `MinimumConfidence` setting (0.80).
- The period, either TIN, the payor name, a total or a tax amount is missing or unreadable.
- No income line was found.

Older model versions give no confidence for table cells. The amount checks (3 months = total, total x rate = tax) still apply to them.

## Check the accuracy

Run the 50 test scans and compare every field by hand. Count two things: fields read wrong, and wrong fields that still scored 0.80 or higher. The second is the dangerous kind. Raise `MinimumConfidence` until it is close to zero.

## Known limits

- A 2307 and its support form in one PDF: only the certificate on page 1 is read. Scan them separately until open item 6 in `decisions.md` is answered.
- A certificate that continues on a second page needs manual correction.
