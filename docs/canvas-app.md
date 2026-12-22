# Canvas app

The app is called **EasyWT** in the BuloyDev environment. `canvas/build.py` writes its source to `canvas/src/`, and the source is loaded into the open app through the Canvas Authoring MCP server.

| Screen | State |
|---|---|
| Dashboard, Intake, Approvals, Review, Recon, Reports, Users | Built and approved |
| Ask AI | Placeholder until the agent is built |

Uploading an Oracle report works through the EasyWT Read file flow. Scan uploads, downloads and Excel exports need the SharePoint flows. Until then their buttons are off, controlled by the formula `FilesReady` in `App.Formulas`. The buttons get their flow calls when the flows are added.

## Rules it follows

- Every change to a certificate, support form, SAWT file or recon is a call such as `Environment.ewt_Approve(...)`, and Dataverse checks it again.
- The app writes directly to two tables only: **Saved reports**, where people see only their own rows, and **User profiles**, which only Admins can change.
- Roles come from `ewt_GetMyAccess`. They only decide which buttons show.
- Text read from a scan goes through `EncodeHTML` before it is placed in the form view.
- Lists are filtered and sorted in Dataverse.
- Bulk approval takes Valid certificates only, at most 200 at a time. Select all takes the oldest 200.

## Settings in Studio

- **Settings > Display:** Landscape, with Scale to fit off. The app was created with the phone layout, and the screens are laid out for a desktop.
- **Settings > Updates > Coauthoring:** on, while the source is being loaded.
- The tables must include **Environment**, which holds the EasyWT actions, and **Users**.

## Changing the app

Edit `canvas/build.py`, run `python3 canvas/build.py`, then compile the folder into the app and save it in Studio. If someone edits the app in Studio, sync those changes back first, or the next compile replaces them.

## Click-through for Approvals and Review

1. Preview the app. Approvals opens on the queue for your role.
2. Choose **All certificates**, then search for a control number.
3. Set validation to **Invalid**, and clear it again.
4. Open an Invalid certificate that needs review. Failed checks are listed first and marked on the form.
5. On **Correct data**, change a field, choose **Save**, and check that the result updates.
6. With a second account that has an approver role and did not upload the certificate, pick valid ones and choose **Approve**. The box shows the count and totals.
7. Reject one. **Reject** stays off until a reason is typed.

## Click-through for the other screens

1. **Dashboard:** choose a year, then open a line under Waiting now. Approvals opens on that queue.
2. **Intake:** filter by Duplicate and read the reason. Open a control number.
3. **Reports, SAWT files:** Run report stays off for a quarter without completed certificates.
4. **Reports, Customized:** pick columns and dates, choose **Count rows**, save the settings, then open them again.
5. **Reports, Date logic:** compare the rows with `docs/decisions.md`.
6. **Users, as an Admin:** add yourself by email, then turn the notification off and on.
7. **Recon:** upload an Oracle report for its year and quarter. The counts and results appear, and a certificate number opens its review.
