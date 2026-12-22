# Decisions, rules and open items

## Decisions

| Topic | Decision | Difference from the FDS |
|---|---|---|
| Data | Dataverse; SharePoint for scan folder and PDF archive | FDS uses SharePoint |
| Capture | AI Builder; scan folder plus app upload | Replaces OpenText Capture Center |
| Approvals | Tax Approver, Tax Sr. Manager, Controller | SM Approver removed |
| After first approval | Moves to the second approver automatically | Removes the manual submit step |
| Layout | Left menu; document beside its checks | FDS has a top menu and separate pages |
| Bulk approval | Valid only, showing count and totals | FDS approves all pages, Provisional included |
| Provisional | Opened one by one; approving needs a reason | New |
| SAWT | Fully approved certificates only | FDS does not say |
| Oracle recon | Release 1, by Excel upload | Same process |
| Agent | Status, validation help, report preparation. Cannot approve, reject or edit | New |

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

## Rules added while building the library

- Quarters use the Philippine calendar day, because Dataverse stores times in UTC.
- Names are compared without case, punctuation or accents, and `&` equals "and". The DAT file uses the same cleaned names.
- Bulk approval is all or nothing: one unsuitable certificate stops the whole batch.
- After a rejection, a corrected certificate starts a new round, so earlier approvers can approve it again.
- Recon has three more results than planned: Missing Reference (Oracle row has no reference number), Reversed (Oracle amounts net to zero, so the customer is not chased) and Not In Oracle.
- Matched but provisional certificates also notify AR/AP, as FDS process P6 shows.
