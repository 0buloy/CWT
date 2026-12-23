# Reading the scans and the intake flows

Two Copilot Studio prompts turn scans into data: one reads 2307 certificates, the other support forms. The flows pass each raw result to `ewt_SaveReading`, which converts dates and amounts, checks the certificate and routes it.

**Field names must match the lists below exactly.** A name that differs is treated as not read.

## Set up the 2307 prompt

1. In [Copilot Studio](https://copilotstudio.microsoft.com), pick the environment, then **Tools > New tool > Prompt**. Name it `EasyWT 2307 reader`.
2. **Add content > Image or document**. Keep the name **Document input**: the flow looks for that name.
3. Below it, paste the text of [prompt-2307.txt](prompt-2307.txt).
4. Choose the **Standard** model and the output **JSON**.
5. Test it with a made-up scan, then **Save**. The editor saves only after a test.
6. Copy the id from the prompt's address: the part between `/tools/` and `_Prompt`. Put it in the setting **EasyWT 2307 model**.

If you change a field name, change `src/plugins/Reading.cs` and the prompt together, and test both.

### Good to know

- **A person checks every certificate the prompt reads.** A prompt gives no confidence score. It lists the fields it was unsure about, and those show in the file's details on Intake, but it can also be wrong without saying so.
- A TIN that does not have 9, 12 or 14 digits is listed in the file's details too. A wrong digit in a TIN of the right length is not noticed, unless it is the payor's or payee's TIN: those are compared with the lists.
- Expect mistakes in TINs printed in boxes, in names covered by a signature and in handwriting. Amounts and dates were read well in our tests.
- The model's temperature is fixed, so reading the same scan twice can give slightly different answers.
- The editor showed 4.5 to 6 Copilot Credits for a one-page scan. Testing in the editor is free, the flow is not. All pages of a file are read, so scan one certificate per file.
- Microsoft lists the current prompt models in Asia as ones that [may process data outside the region](https://learn.microsoft.com/en-us/microsoft-copilot-studio/prompt-model-availability). The data protection officer must approve that before real use.
- Microsoft replaces prompt models from time to time and says answers can change. Repeat the accuracy check after a change.

### Why not AI Builder

A model trained on five certificates from five payors scored 42%, because every payor fills in the form differently. The prompt needed no training and read the same kind of scan far better. `ewt_SaveReading` still accepts the result of an AI Builder 2307 model with the same field names, plus `PayorSignature` and `PayeeSignature` for the two signatures.

## Set up the support form prompt

Follow the same steps with the name `EasyWT support form reader` and the text of [prompt-support.txt](prompt-support.txt). Put its id in the setting **EasyWT support form model**.

- **Nobody approves a support form, and its lines cannot be corrected in the app.** They go straight into reconciliation. **Please check** lists what may be wrong. It shows in the file's details on Intake, and in amber on the certificate's **Support form** tab in Review.
- EasyWT warns when the lines do not add up to the totals printed on the form, a reference or CWT amount is missing, a date is unreadable, or the payor's TIN differs from the 2307 it is paired with. A form without printed totals does not get the first check.
- In our test, eight clean made-up forms were read without a mistake. On three fax-quality copies every reference, date and CWT was right, two tax bases were one digit off and every TIN was wrong. The total check finds the first, the comparison with the 2307 the second.
- The layouts customers really use have not been tried yet.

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
| EasyWT 2307 model | The id of the prompt, see above |
| EasyWT support form model | The id of the support form prompt |

Then open **Connection references**, connect **EasyWT SharePoint** and **EasyWT Dataverse**, and turn on both flows. The Dataverse connection must use an account with the EasyWT Service role.

## What the flows do

1. A new file starts the flow, which computes its hash and registers it. A repeated file stops here as Duplicate.
2. The prompt for that kind of document reads it.
3. The result is saved. A 2307 read by the prompt goes to Needs review. After a person has checked it, it goes to the Tax Approver.
4. If anything fails, the file shows as Failed with the reason. Resubmitting the same flow run keeps the control number.

A support form pairs itself when its file name contains the control number, for example `1226-00001 support.pdf`. Otherwise a Tax User pairs it on the Intake screen.

File contents and readings are hidden from the flow run history, because they hold tax data.

## When a certificate waits for a person

- It was read by the prompt.
- With an AI Builder model: any field read with confidence below the `MinimumConfidence` setting (0.80).
- The period, either TIN, the payor name, a total or a tax amount is missing or unreadable.
- No income line was found.

The amount checks (3 months = total, total x rate = tax) still apply to them.

## Check the accuracy

Run 50 test scans and compare every field by hand. Count two things: fields read wrong, and wrong fields the prompt did not list as unsure. The second is the dangerous kind. Decide from that count whether a person must keep checking every certificate.

## Known limits

- A 2307 and its support form in one PDF: the result is not reliable. Scan them separately until open item 6 in `decisions.md` is answered.
- A certificate that continues on a second page needs manual correction.
