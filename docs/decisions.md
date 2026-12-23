# Decisions, rules and open items

## Decisions

| Topic | Decision | Difference from the FDS |
|---|---|---|
| Data | Dataverse; SharePoint for scan folder and PDF archive | FDS uses SharePoint |
| Capture | Copilot Studio prompts read 2307s and support forms; scan folder plus app upload. Changed from AI Builder on December 23, 2026 | Replaces OpenText Capture Center |
| Approvals | Tax Approver, Tax Sr. Manager, Controller | SM Approver removed |
| After first approval | Moves to the second approver automatically | Removes the manual submit step |
| Layout | Left menu; document beside its checks | FDS has a top menu and separate pages |
| Bulk approval | Valid only, showing count and totals | FDS approves all pages, Provisional included |
| Provisional | Opened one by one; approving needs a reason | New |
| SAWT | Fully approved certificates only | FDS does not say |
| Oracle recon | Release 1, by Excel upload | Same process |
| Agent | Status, validation help, report preparation. Cannot approve, reject or edit | New |
| Agent engine and place | GitHub Copilot harness; chat in Microsoft Teams, opened from the Ask AI screen. Chat inside the app was dropped because it needs an app registration that IT would have to approve | New |

## Certificate route

`Extracting > Needs review > Tax Approver > Tax Sr. Manager > Controller > Completed`

- Rejected by the Tax Approver: returns to AR/AP. Rejected later: returns to the Tax User. A reason is required.
- A corrected certificate restarts at the Tax Approver.
- Invalid certificates cannot enter approval.
- Nobody approves a certificate they uploaded or edited, or approves the same one at two levels.

## SAWT quarter by scan date

| Scanned | Quarter |
|---|---|
| Jan 1 to end of Feb, Feb 29 included | Q4 prior year |
| Mar 1 to Apr 15 | 2307 for current year: Q1 current year. 2307 for prior year: Q4 prior year |
| Apr 16 to May 31 | Q1 current year |
| Jun 1 to Aug 31 | Q2 current year |
| Sep 1 to Nov 30 | Q3 current year |
| Dec 1 to Dec 31 | Q4 current year |

The FDS prints "current year" for both March rules and sends January and February scans to Q4 of the current year. The project owner confirmed the version above.

## Validation

| Result | Checks |
|---|---|
| Invalid | Period outside taxable year; unknown ATC; nature of income not matching ATC; no monthly amount; total not equal to the 3 months; tax not equal to total x rate beyond tolerance |
| Provisional | Payee TIN, name, address or ZIP mismatch; payor TIN or name mismatch; payor address or ZIP missing; signatory details missing |

The prototype shows 10 of these checks. The rules library covers all of them, line by line.

## Open items for the Tax team

| # | Question | Default until answered |
|---|---|---|
| 1 | What is the tax-withheld tolerance? The FDS text is cut off | 0.01, as a setting |
| 2 | Does the DAT trailer carry totals? FDS samples disagree | Yes |
| 3 | Is the `_V1` suffix removed before sending to BIR? | Kept in the register, removed for BIR |
| 4 | Are FHBC and WPCS two filing companies? | Support several companies |
| 5 | Is Approver 3 the Controller? The FDS gives two job titles | Yes |
| 6 | Is a 2307 scanned together with its support form? | Accept both; pair manually if separate |
| 7 | A 2307 for January of this year scanned in January or February goes to Q4 of last year, so it fails the taxable-year check. The same happens to a prior-year 2307 scanned from April 16. Is that right? | Marked Invalid for a person to handle |
| 8 | Should several certificates from one payor with the same ATC be added into one SAWT line? | One line per certificate and ATC |
| 9 | Which Oracle column holds the reference number on the support form: Transaction Number or SI Number? | Transaction Number. Change it in the `OracleReferenceColumn` setting |
| 10 | A support form cannot be paired with a certificate that is already completed. If the form arrives late, recon reports its references as Pending 2307. Should a Tax User be able to pair it afterwards? | Not possible. Pair before the last approval |
| 11 | Must the nature of income match the official ATC wording exactly? Payors often write their own | Yes, otherwise Invalid |
| 12 | Some payors print the ATC once, above several income lines. May those lines take the code from above? | No. A line without a code is Invalid |
| 13 | Should a person approve support forms, or be able to correct their lines, before they are used in recon? | No. Doubts are shown on Intake and on Review's Support form tab |

## Rules added while building the library

- Quarters use the Philippine calendar day, because Dataverse stores times in UTC.
- Names are compared without case, punctuation or accents, and `&` equals "and". The DAT file uses the same cleaned names.
- Bulk approval is all or nothing: one unsuitable certificate stops the whole batch.
- After a rejection, a corrected certificate starts a new round, so earlier approvers can approve it again.
- Recon has three more results than planned: Missing Reference (Oracle row has no reference number), Reversed (Oracle amounts net to zero, so the customer is not chased) and Not In Oracle.
- Matched but provisional certificates also notify AR/AP, as FDS process P6 shows.

## Rules added while building the Dataverse solution

- A certificate with the same payor TIN, period, ATC and amounts as another is Invalid. A copy sitting with AR/AP does not count, so a corrected replacement is accepted.
- When there are several companies, a payee TIN that matches none of them is Invalid, because the SAWT needs to know which company it belongs to. With one company, a TIN mismatch stays Provisional.
- A certificate without a usable payor TIN stops the SAWT run and is named in the message.
- Every SAWT run is a new version, even when nothing changed.
- SAWT can be generated by Tax Users, approvers and Admins. Recon can be run by Tax Users and AR/AP.
- One bulk approval covers at most 200 certificates.

## Rules added while building the intake

- The flow passes the raw AI result to Dataverse, which interprets it. The flow holds no business rules.
- If the period, a TIN, the payor name, a total or a tax amount is missing or unreadable, the certificate waits for a person whatever its other scores.
- A certificate read by the prompt always waits for a person, because a prompt gives no confidence score. The fields it was unsure about are listed in the file's details.
- A file that failed keeps its control number when it is tried again. The same content at a different address is a duplicate.
- A support form whose file name contains a control number is paired with that certificate automatically.
- A support form is stored even when something looks wrong. Its details then name the doubts: totals that do not add up, missing values, or a payor TIN whose first 9 digits differ from the 2307's. The doubts stay visible after pairing by hand.
- Support forms may contain negative lines, for credit memos.

## Rules added while building the canvas app

- Emails are one summary each weekday morning, sent only to people whose notifications are on in Users and who have something waiting. Admins are also told about files that could not be read.
- An Oracle report is refused as a whole if any line has no valid amount. Its total row is skipped only when it equals the lines above it.
- Customized reports have one row per income line. If a certificate was rejected, its earlier approval dates no longer count.
- Report periods are limited to one year at a time.
- The app imports an Oracle report as the person using it. The flow only reads the file, so the role check stays in Dataverse.
- The archive copies scans by the date a certificate was completed, not by its SAWT quarter.

## Rules added while building the assistant

- The assistant cannot create a SAWT file, because every run is a new numbered version for filing. It names the Reports screen instead.
- It does not recommend approving or rejecting. It says whether you may decide, by the same rule the approval uses.
- It never shows a TIN.
- "Waiting for me" is the same list as the daily summary email.
- A search without dates covers the last 12 months. Open certificates and exact control numbers are found whatever their age.
