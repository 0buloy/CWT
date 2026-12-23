# Flows

All flows are in the EasyWT solution and are imported switched off. They hold no business rules: Dataverse decides, the flows carry files and emails. `solution/build.py` generates them, and `python3 tests/flows_test.py` checks their names, links and dates.

| Flow | Starts when | What it does | Runs as |
|---|---|---|---|
| EasyWT Intake 2307, Intake support form | A scan arrives in its folder | Registers the file, reads it with the prompt or AI Builder, saves the result. If that fails, emails the Admins whose notifications are on | Service account |
| EasyWT Read file | Someone uploads an Oracle report | Hands the file to the app, which calls `ewt_ImportOracleReport` as that person. Needs no connection | Person using the app |
| EasyWT Save file | Someone uploads a scan, or downloads a SAWT file or Excel export | Saves the file in SharePoint and returns its link | Person using the app |
| EasyWT Get scan | Someone opens the scan in Review | Returns the PDF or picture. Refuses links outside the EasyWT site | Person using the app |
| EasyWT Agent (four flows) | The assistant uses a tool | Reads certificates or builds a report, see [agent.md](agent.md). Cannot change a certificate | Person asking |
| EasyWT Daily summary | Weekdays at 7:45 AM, Philippine time | Sends one email per person with something waiting. Public holidays are not skipped | Service account |
| EasyWT Quarterly archive | 2:00 AM on January 5, April 5, July 5 and October 5 | Copies the scans of certificates completed in the last quarter. Never moves or deletes an original | Service account |

## Set up

1. In the SharePoint site, make two document libraries with these folders:

   | Library | Folders |
   |---|---|
   | EasyWT Scans | `2307`, `Support forms` |
   | EasyWT Files | `Exports`, `Archive` |

2. In **Solutions > EasyWT > Environment variables**, set the scan settings listed in [ai-model.md](ai-model.md) and these three:

   | Setting | Value |
   |---|---|
   | EasyWT environment address | `https://<your environment>.crm5.dynamics.com`, used by the assistant |
   | EasyWT files folder | `/EasyWT Files/Exports` |
   | EasyWT archive folder | `/EasyWT Files/Archive` |

   Leave out the slash at the end of the site address.
3. In **Connection references**, connect **EasyWT SharePoint**, **EasyWT Dataverse** and **EasyWT Outlook** with the service account. Emails are sent from the Outlook account you connect here.
4. Turn the flows on. Turn on Intake 2307 only when the prompt is saved, and Intake support form only when its model is published. The intake flows need all three connections, Outlook included.
5. In the app in Studio, open the **Power Automate** pane and add **EasyWT Read file**, **EasyWT Save file** and **EasyWT Get scan**. Anyone who uses the app is asked for their own SharePoint connection the first time.

## SharePoint access

- People who upload need permission to add files to EasyWT Scans. People who download need it for EasyWT Files.
- **Everyone with access to EasyWT Files can open every export in it.** Give access only to people who may see all certificates.
- The person who uploads a scan is its uploader in EasyWT, and may not approve it.

## Good to know

- Uploads and exports get the date and time in front of their name, so a file never replaces another. SAWT files keep their exact name.
- The archive flow can be run again for the same quarter by hand. Copies that are already there are left alone. If a whole quarter was missed, it is not picked up later: run the flow by hand before the next quarter ends.
- A scan whose link is outside the EasyWT site is not archived.
- File contents are hidden from the run history, because they hold tax data.
- If a flow fails, Power Automate tells the flow's owner. Only failed scans also go to the EasyWT Admins.
