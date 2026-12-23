#!/usr/bin/env python3
"""Writes the unpacked EasyWT solution (solution/src) from the table definitions below.

Run from the repository root after building the plug-in:
    dotnet build src/plugins -c Release
    python3 solution/build.py
    pac solution pack --zipfile solution/EasyWT.zip --folder solution/src
    python3 solution/build.py verify solution/EasyWT.zip
Once the solution lives in a tenant, export from there and stop using this script.
"""
import json, pathlib, re, shutil, uuid
from xml.sax.saxutils import escape, quoteattr

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "solution" / "src"
VERSION = "1.5.0.2"
FIRST = "1.0.0.0"  # version in which the tables and plug-in were introduced
OPTION_BASE = 256030000
NS = uuid.UUID("e3a10000-0000-4000-8000-00000000ffff")
gid = lambda name: str(uuid.uuid5(NS, name))

CHOICES = {  # same order as the C# enums
    "ewt_stage": ("Stage", ["Extracting", "Needs review", "Tax Approver", "Tax Sr. Manager", "Controller", "Completed", "With AR/AP"]),
    "ewt_validation": ("Validation", ["Valid", "Provisional", "Invalid"]),
    "ewt_action": ("Action", ["Extracted", "Edited", "Submitted", "Approved", "Rejected", "Returned to AR/AP", "Sent to Tax User"]),
    "ewt_periodmatch": ("Period match", ["Any", "Current year", "Earlier year"]),
    "ewt_intakestatus": ("Intake status", ["Extracting", "Ready", "Failed", "Duplicate", "Unpaired"]),
    "ewt_reconresult": ("Recon result", ["Matched", "Amount difference", "Pending 2307", "Missing reference", "Reversed", "Not in Oracle"]),
}

# Column types: s<length> text, m<length> long text, i whole number, d2/d4 decimal, b yes/no, D date only, T date and time,
# c:<choice>, l:<table> lookup. A trailing ! makes the column required.
SIGN = lambda p, label: {f"ewt_{p}signed": (f"{label} signed", "b"), f"ewt_{p}signname": (f"{label} signatory name", "s200"),
                         f"ewt_{p}signtitle": (f"{label} signatory title", "s200"), f"ewt_{p}signtin": (f"{label} signatory TIN", "s30")}
CERT = ("Certificate", "l:ewt_certificate!")
TABLES = {
    # table: (label, plural, name column label, name length, columns, key columns, group)
    "ewt_legalentity": ("Company", "Companies", "Name", 200, {"ewt_tin": ("TIN", "s30!"), "ewt_registeredname": ("Registered name", "s200!"), "ewt_rdocode": ("RDO code", "s10"), "ewt_lockstamp": ("Lock stamp", "s50")}, ["ewt_tin"], "ref"),
    "ewt_branch": ("Branch", "Branches", "Name", 200, {"ewt_legalentityid": ("Company", "l:ewt_legalentity!"), "ewt_tin": ("TIN", "s30!"), "ewt_address": ("Registered address", "s500!"), "ewt_zip": ("ZIP code", "s10!")}, ["ewt_tin"], "ref"),
    "ewt_payor": ("Payor", "Payors", "Registered name", 200, {"ewt_tin": ("TIN", "s30!"), "ewt_address": ("Registered address", "s500"), "ewt_zip": ("ZIP code", "s10"), "ewt_email": ("Contact email", "s200")}, ["ewt_tin"], "ref"),
    "ewt_atccode": ("ATC code", "ATC codes", "Code", 20, {"ewt_nature": ("Nature of income", "s500!"), "ewt_ratepercent": ("Rate percent", "d4!")}, ["ewt_name"], "ref"),
    "ewt_daterule": ("Date rule", "Date rules", "Name", 100, {"ewt_fromday": ("From (MMDD)", "i!"), "ewt_untilday": ("Until (MMDD)", "i!"), "ewt_period": ("2307 period", "c:ewt_periodmatch!"), "ewt_quarter": ("Quarter", "i!"), "ewt_yearoffset": ("Year offset", "i!")}, [], "ref"),
    "ewt_setting": ("Setting", "Settings", "Name", 100, {"ewt_value": ("Value", "s500!"), "ewt_description": ("Description", "s500")}, ["ewt_name"], "ref"),
    "ewt_userprofile": ("User profile", "User profiles", "Name", 200, {"ewt_userid": ("User", "l:systemuser!"), "ewt_receivenotification": ("Email notifications", "b")}, ["ewt_userid"], "ref"),
    "ewt_sequence": ("Number series", "Number series", "Month", 10, {"ewt_lastnumber": ("Last number", "i!"), "ewt_lockstamp": ("Lock stamp", "s50")}, ["ewt_name"], "sys"),
    "ewt_certificate": ("Certificate", "Certificates", "Control number", 20, {
        "ewt_legalentityid": ("Company", "l:ewt_legalentity"), "ewt_stage": ("Stage", "c:ewt_stage!"), "ewt_validation": ("Validation", "c:ewt_validation!"), "ewt_rejected": ("Rejected", "b"),
        "ewt_scandate": ("Scan date", "D!"), "ewt_uploadedbyid": ("Uploaded by", "l:systemuser!"), "ewt_lastactivityon": ("Last activity", "T"), "ewt_documenturl": ("Document link", "s2000"),
        "ewt_lowconfidence": ("Low reading confidence", "b"), "ewt_confidence": ("Reading confidence", "d4"), "ewt_sawtyear": ("SAWT year", "i"), "ewt_sawtquarter": ("SAWT quarter", "i"),
        "ewt_periodfrom": ("Period from", "D"), "ewt_periodto": ("Period to", "D"), "ewt_payeetin": ("Payee TIN", "s30"), "ewt_payeename": ("Payee name", "s200"), "ewt_payeeaddress": ("Payee address", "s500"), "ewt_payeezip": ("Payee ZIP code", "s10"),
        "ewt_payortin": ("Payor TIN", "s30"), "ewt_payorname": ("Payor name", "s200"), "ewt_payoraddress": ("Payor address", "s500"), "ewt_payorzip": ("Payor ZIP code", "s10"), **SIGN("payor", "Payor"), **SIGN("payee", "Payee"),
        "ewt_totalbase": ("Tax base", "d2"), "ewt_totaltax": ("Tax withheld", "d2"), "ewt_contenthash": ("Content hash", "s64"), "ewt_lockstamp": ("Lock stamp", "s50")}, ["ewt_name"], "txn"),
    "ewt_incomeline": ("Income line", "Income lines", "Name", 50, {"ewt_certificateid": CERT, "ewt_lineno": ("Line", "i"), "ewt_nature": ("Nature of income", "s500"), "ewt_atc": ("ATC", "s20"), "ewt_month1": ("1st month", "d2"), "ewt_month2": ("2nd month", "d2"), "ewt_month3": ("3rd month", "d2"), "ewt_total": ("Total", "d2"), "ewt_taxwithheld": ("Tax withheld", "d2")}, [], "txn"),
    "ewt_validationresult": ("Validation result", "Validation results", "Check", 100, {"ewt_certificateid": CERT, "ewt_lineno": ("Order", "i"), "ewt_passed": ("Passed", "b"), "ewt_iffailed": ("Result if failed", "c:ewt_validation"), "ewt_message": ("Message", "s500")}, [], "txn"),
    "ewt_approvalhistory": ("Approval history", "Approval history", "Name", 200, {"ewt_certificateid": CERT, "ewt_step": ("Step", "i!"), "ewt_action": ("Action", "c:ewt_action!"), "ewt_fromstage": ("From stage", "c:ewt_stage"), "ewt_tostage": ("To stage", "c:ewt_stage"), "ewt_actorid": ("Done by", "l:systemuser"), "ewt_on": ("Done on", "T"), "ewt_reason": ("Reason", "m2000")}, ["ewt_certificateid", "ewt_step"], "txn"),
    "ewt_intakefile": ("Intake file", "Intake files", "File name", 400, {"ewt_status": ("Status", "c:ewt_intakestatus!"), "ewt_detail": ("Detail", "m2000"), "ewt_issupportform": ("Support form", "b"), "ewt_certificateid": ("Certificate", "l:ewt_certificate"), "ewt_uploadedbyid": ("Uploaded by", "l:systemuser"), "ewt_filehash": ("File hash", "s128"), "ewt_documenturl": ("Document link", "s2000"), "ewt_lockstamp": ("Lock stamp", "s50")}, [], "flow"),
    "ewt_supportform": ("Support form", "Support forms", "Name", 400, {"ewt_certificateid": ("Certificate", "l:ewt_certificate"), "ewt_intakefileid": ("Intake file", "l:ewt_intakefile"), "ewt_documenturl": ("Document link", "s2000"), "ewt_payorname": ("Payor name", "s200"), "ewt_payortin": ("Payor TIN", "s30")}, [], "txn"),
    "ewt_supportline": ("Support line", "Support lines", "Reference number", 200, {"ewt_supportformid": ("Support form", "l:ewt_supportform!"), "ewt_refkey": ("Reference key", "s200"), "ewt_refdate": ("Reference date", "D"), "ewt_taxbase": ("Tax base", "d2"), "ewt_vat": ("VAT", "d2"), "ewt_cwt": ("CWT", "d2")}, [], "txn"),
    "ewt_sawtrun": ("SAWT run", "SAWT runs", "File name", 200, {"ewt_birfilename": ("BIR file name", "s200"), "ewt_legalentityid": ("Company", "l:ewt_legalentity!"), "ewt_year": ("Year", "i!"), "ewt_quarter": ("Quarter", "i!"), "ewt_version": ("Version", "i!"), "ewt_linecount": ("Lines", "i"), "ewt_totalbase": ("Tax base", "d2"), "ewt_totaltax": ("Tax withheld", "d2"), "ewt_content": ("File content", "m1048576"), "ewt_generatedbyid": ("Generated by", "l:systemuser"), "ewt_generatedon": ("Generated on", "T")}, ["ewt_legalentityid", "ewt_year", "ewt_quarter", "ewt_version"], "txn"),
    "ewt_sawtrunline": ("SAWT run line", "SAWT run lines", "Control number", 20, {"ewt_sawtrunid": ("SAWT run", "l:ewt_sawtrun!"), "ewt_certificateid": CERT, "ewt_lineno": ("Sequence", "i"), "ewt_taxbase": ("Tax base", "d2"), "ewt_taxwithheld": ("Tax withheld", "d2")}, [], "txn"),
    "ewt_reconbatch": ("Recon batch", "Recon batches", "Name", 200, {"ewt_year": ("Year", "i!"), "ewt_quarter": ("Quarter", "i!"), "ewt_processed": ("Processed", "b"), "ewt_lockstamp": ("Lock stamp", "s50")}, [], "flow"),
    "ewt_oracleline": ("Oracle line", "Oracle lines", "Name", 200, {"ewt_reconbatchid": ("Recon batch", "l:ewt_reconbatch!"), "ewt_reference": ("Reference number", "s200"), "ewt_partner": ("Trading partner", "s200"), "ewt_amount": ("Net CWT", "d2!")}, [], "flow"),
    "ewt_reconline": ("Recon result", "Recon results", "Reference number", 200, {"ewt_reconbatchid": ("Recon batch", "l:ewt_reconbatch!"), "ewt_partner": ("Trading partner", "s200"), "ewt_oraclecwt": ("Oracle CWT", "d2"), "ewt_supportcwt": ("Support form CWT", "d2"), "ewt_difference": ("Difference", "d2"), "ewt_result": ("Result", "c:ewt_reconresult"), "ewt_controlnumbers": ("Control numbers", "m2000"), "ewt_notifyarap": ("Notify AR/AP", "b")}, [], "txn"),
    "ewt_savedreport": ("Saved report", "Saved reports", "Name", 200, {"ewt_columns": ("Columns", "m4000"), "ewt_datecolumn": ("Date column", "s100")}, [], "own"),
}

# Custom APIs: C# class, description, inputs, outputs. Types: s text, i whole number, b yes/no. ? means optional.
STAGE = {"Stage": "s"}
APIS = {
    "ewt_RegisterDocument": ("RegisterDocument", "Records a scanned file and issues a control number", {"FileName": "s", "FileHash": "s", "DocumentUrl": "s", "UploadedByEmail": "s", "IsSupportForm": "b"}, {"IntakeFileId": "s", "CertificateId": "s", "ControlNumber": "s", "IsDuplicate": "b"}),
    "ewt_SaveExtraction": ("SaveExtraction", "Stores and checks what AI Builder read", {"CertificateId": "s", "DataJson": "s"}, {**STAGE, "Validation": "s"}),
    "ewt_SaveSupportForm": ("SaveSupportForm", "Stores a support form", {"IntakeFileId": "s", "DataJson": "s", "CertificateId": "s?"}, {"SupportFormId": "s"}),
    "ewt_PairSupportForm": ("PairSupportForm", "Links a support form to its certificate", {"IntakeFileId": "s", "CertificateId": "s"}, {}),
    "ewt_SaveCorrection": ("SaveCorrection", "Saves a Tax User's correction and optionally submits it", {"CertificateId": "s", "DataJson": "s", "Submit": "b"}, {**STAGE, "Validation": "s"}),
    "ewt_Approve": ("Approve", "Approves one certificate, or several valid ones", {"CertificateIds": "s", "Reason": "s?"}, {"ApprovedCount": "i"}),
    "ewt_Reject": ("Reject", "Rejects a certificate", {"CertificateId": "s", "Reason": "s"}, STAGE),
    "ewt_ReturnToArAp": ("ReturnToArAp", "Returns a certificate from review to AR/AP", {"CertificateId": "s", "Reason": "s"}, STAGE),
    "ewt_SendToTaxUser": ("SendToTaxUser", "Sends a certificate from AR/AP back to the Tax User", {"CertificateId": "s", "Reason": "s"}, STAGE),
    "ewt_GenerateSawt": ("GenerateSawt", "Creates the next version of a SAWT DAT file", {"LegalEntityId": "s", "Year": "i", "Quarter": "i"}, {"SawtRunId": "s", "FileName": "s", "Content": "s"}),
    "ewt_RunRecon": ("RunRecon", "Compares an Oracle report with the support forms", {"ReconBatchId": "s"}, {"Matched": "i", "AmountDifference": "i", "Pending": "i"}),
}
APIS.update({
    "ewt_GetFileHash": ("GetFileHash", "Returns the SHA-256 hash of a file, for the duplicate check", {"Content": "s"}, {"Hash": "s"}),
    "ewt_SaveReading": ("SaveReading", "Stores the raw AI result of a 2307 or support form", {"IntakeFileId": "s", "PredictionJson": "s"}, {"Result": "s"}),
    "ewt_ReportFailure": ("ReportFailure", "Marks a file that could not be processed", {"FileName": "s", "DocumentUrl": "s", "Detail": "s", "IsSupportForm": "b"}, {"NotifyEmails": "s"}),
    "ewt_GetMyAccess": ("GetMyAccess", "Returns the EasyWT roles of the person using the app", {}, {"Roles": "s", "UserId": "s"}),
    "ewt_GetDashboard": ("GetDashboard", "Counts certificates for the dashboard", {"Year": "i"}, {"Json": "s"}),
    "ewt_ImportOracleReport": ("ImportOracleReport", "Reads an Oracle CWT report from Excel and reconciles it", {"FileName": "s", "Content": "s", "Year": "i", "Quarter": "i"}, {"ReconBatchId": "s", "Matched": "i", "AmountDifference": "i", "Pending": "i"}),
    "ewt_ExportReport": ("ExportReport", "Builds a report as an Excel file", {"Report": "s", "OptionsJson": "s"}, {"FileName": "s", "Content": "s", "RowCount": "i"}),
    "ewt_FindCertificates": ("FindCertificates", "Finds certificates for the assistant. Read only", {"Search": "s?", "Status": "s?", "Validation": "s?", "From": "s?", "To": "s?"}, {"Json": "s"}),
    "ewt_ExplainCertificate": ("ExplainCertificate", "Explains one certificate for the assistant. Read only", {"ControlNumber": "s"}, {"Json": "s"}),
    "ewt_GetDailySummary": ("GetDailySummary", "Lists the daily summary emails to send", {}, {"Json": "s"}),
})
API_TYPE = {"b": 0, "i": 7, "s": 10}
ROLES = ["Tax User", "AR/AP", "Approver 1", "Approver 2", "Approver 3", "Admin", "Super Admin", "Service"]
role_id = lambda i: f"e3a10000-0000-4000-8000-{i + 1:012d}"

# Settings that differ per environment: schema name -> (label, help)
ENV = {
    "ewt_ScanSite": ("EasyWT scan site", "Address of the SharePoint site that receives the scans"),
    "ewt_ScanLibrary": ("EasyWT scan library", "Id of the document library that receives the scans"),
    "ewt_Folder2307": ("EasyWT 2307 folder", "Folder for 2307 scans, for example /EasyWT Scans/2307"),
    "ewt_FolderSupport": ("EasyWT support form folder", "Folder for support form scans, for example /EasyWT Scans/Support forms"),
    "ewt_FolderFiles": ("EasyWT files folder", "Folder for SAWT files and Excel exports, for example /EasyWT Files/Exports"),
    "ewt_FolderArchive": ("EasyWT archive folder", "Folder for copies of completed scans, for example /EasyWT Files/Archive"),
    "ewt_DataverseUrl": ("EasyWT environment address", "Address of this Dataverse environment, for example https://sample.crm5.dynamics.com, without a slash at the end"),
    "ewt_Model2307": ("EasyWT 2307 model", "Id of the saved Copilot Studio prompt that reads 2307 certificates"),
    "ewt_ModelSupport": ("EasyWT support form model", "Id of the published AI Builder model that reads support forms"),
}
CONNECTIONS = {"ewt_SharePoint": ("EasyWT SharePoint", "shared_sharepointonline"), "ewt_Dataverse": ("EasyWT Dataverse", "shared_commondataserviceforapps"), "ewt_Outlook": ("EasyWT Outlook", "shared_office365")}
FLOWS = {  # name -> function that builds it, below
    "EasyWT Intake 2307": lambda: intake("ewt_Folder2307", "ewt_Model2307", False), "EasyWT Intake support form": lambda: intake("ewt_FolderSupport", "ewt_ModelSupport", True),
    "EasyWT Read file": lambda: read_file(), "EasyWT Save file": lambda: save_file(), "EasyWT Get scan": lambda: get_scan(),
    "EasyWT Daily summary": lambda: daily_summary(), "EasyWT Quarterly archive": lambda: quarterly_archive(),
    "EasyWT Agent Get overview": lambda: agent_overview(), "EasyWT Agent Find certificates": lambda: agent_find(),
    "EasyWT Agent Explain certificate": lambda: agent_explain(), "EasyWT Agent Prepare report": lambda: agent_report(),
}
MODEL = "Sonnet46"  # the default model of the pac tool; change it in Copilot Studio before it retires on 1 Feb 2027
# The only actions the assistant may reach. None of them changes a certificate, and the build stops if a flow calls another one.
AGENT_MAY_CALL = {"ewt_GetMyAccess", "ewt_GetDashboard", "ewt_FindCertificates", "ewt_ExplainCertificate", "ewt_ExportReport"}

HEAD = '<?xml version="1.0" encoding="utf-8"?>\n'
XSI = 'xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"'
names = lambda text: f'<displaynames><displayname description={quoteattr(text)} languagecode="1033" /></displaynames>'
FLAGS = "<IsCustomizable>1</IsCustomizable><IsRenameable>1</IsRenameable><CanModifySearchSettings>1</CanModifySearchSettings><CanModifyRequirementLevelSettings>1</CanModifyRequirementLevelSettings><CanModifyAdditionalSettings>1</CanModifyAdditionalSettings>"

def write(path, text):
    p = SRC / path; p.parent.mkdir(parents=True, exist_ok=True)
    # Dataverse takes the first node of these files, so an XML header there breaks the import.
    p.write_text(("" if path.startswith(("customapis/", "environmentvariabledefinitions/", "bots/", "botcomponents/", "Assets/")) else HEAD) + text + "\n", encoding="utf-8")

def attribute(name, kind, body, label, level="none", custom=1, create=1, read=1, update=1, mask="ValidForAdvancedFind|ValidForForm|ValidForGrid"):
    return (f'<attribute PhysicalName="{name}"><Type>{kind}</Type><Name>{name.lower()}</Name><LogicalName>{name.lower()}</LogicalName><RequiredLevel>{level}</RequiredLevel><DisplayMask>{mask}</DisplayMask>'
            f"<ImeMode>auto</ImeMode><ValidForUpdateApi>{update}</ValidForUpdateApi><ValidForReadApi>{read}</ValidForReadApi><ValidForCreateApi>{create}</ValidForCreateApi><IsCustomField>{custom}</IsCustomField><IsAuditEnabled>1</IsAuditEnabled><IsSecured>0</IsSecured>"
            f"<IntroducedVersion>{FIRST}</IntroducedVersion>{FLAGS}{body}{names(label)}</attribute>")

def column(name, label, spec):
    level = "required" if spec.endswith("!") else "none"; spec = spec.rstrip("!"); k, arg = spec[0], spec[1:]
    if k == "s": return attribute(name, "nvarchar", f"<Format>text</Format><MaxLength>{arg}</MaxLength><Length>{int(arg) * 2}</Length>", label, level)
    if k == "m": return attribute(name, "ntext", f"<Format>textarea</Format><MaxLength>{arg}</MaxLength>", label, level)
    if k == "i": return attribute(name, "int", "<Format>none</Format><MinValue>-2147483648</MinValue><MaxValue>2147483647</MaxValue>", label, level)
    if k == "d": return attribute(name, "decimal", f"<MinValue>-100000000000</MinValue><MaxValue>100000000000</MaxValue><Accuracy>{arg}</Accuracy>", label, level)
    if k == "D": return attribute(name, "datetime", "<Format>date</Format><CanChangeDateTimeBehavior>0</CanChangeDateTimeBehavior><Behavior>2</Behavior>", label, level)
    if k == "T": return attribute(name, "datetime", "<Format>datetime</Format><CanChangeDateTimeBehavior>0</CanChangeDateTimeBehavior><Behavior>1</Behavior>", label, level)
    if k == "l": return attribute(name, "lookup", "<LookupStyle>single</LookupStyle><LookupTypes />", label, level)
    if k == "c": return attribute(name, "picklist", f"<AppDefaultValue>-1</AppDefaultValue><OptionSetName>{arg[1:]}</OptionSetName>", label, level)
    options = "".join(f'<option value="{v}"><labels><label description="{t}" languagecode="1033" /></labels></option>' for v, t in ((1, "Yes"), (0, "No")))
    # The option set belongs to the column, so its name includes the table.
    return attribute(name, "bit", f'<AppDefaultValue>0</AppDefaultValue><optionset Name="{{table}}_{name}"><OptionSetType>bit</OptionSetType><IntroducedVersion>{FIRST}</IntroducedVersion><IsCustomizable>1</IsCustomizable>{names(label)}<options>{options}</options></optionset>', label, level)

def status(table, owned):
    def oset(kind, opts): return f'<optionset Name="{table}_{kind}code"><OptionSetType>{"state" if kind == "state" else "status"}</OptionSetType><IntroducedVersion>{FIRST}</IntroducedVersion><IsCustomizable>1</IsCustomizable>{names("Status" if kind == "state" else "Status reason")}{opts}</optionset>'
    lab = lambda t: f'<labels><label description="{t}" languagecode="1033" /></labels>'
    states = f'<states><state value="0" defaultstatus="1" invariantname="Active">{lab("Active")}</state><state value="1" defaultstatus="2" invariantname="Inactive">{lab("Inactive")}</state></states>'
    stats = f'<statuses><status value="1" state="0">{lab("Active")}</status><status value="2" state="1">{lab("Inactive")}</status></statuses>'
    return (attribute("statecode", "state", oset("state", states), "Status", "systemrequired", 0, 0) + attribute("statuscode", "status", oset("status", stats), "Status reason", "none", 0))

def entity(name, d):
    label, plural, name_label, length, cols, keys, group = d
    owned = group == "own"
    attrs = attribute(f"{name}id", "primarykey", "", label, "systemrequired", 0, 1, 1, 0, "ValidForAdvancedFind|RequiredForGrid")
    attrs += attribute("ewt_name", "nvarchar", f"<Format>text</Format><MaxLength>{length}</MaxLength><Length>{length * 2}</Length>", name_label, "required", mask="PrimaryName|ValidForAdvancedFind|ValidForForm|ValidForGrid|RequiredForForm|RequiredForGrid")
    attrs += "".join(column(c, *v).replace("{table}", name) for c, v in cols.items()) + status(name, owned)
    key = ""
    if keys:
        key = (f'<EntityKeys><EntityKey><Name>{name}_key</Name><LogicalName>{name}_key</LogicalName><IntroducedVersion>{FIRST}</IntroducedVersion><IsCustomizable>1</IsCustomizable>{names("Unique " + label.lower())}'
               f'<EntityKeyAttributes>{"".join(f"<AttributeName>{k}</AttributeName>" for k in keys)}</EntityKeyAttributes></EntityKey></EntityKeys>')
    info = (f'<entity Name="{name}"><LocalizedNames><LocalizedName description={quoteattr(label)} languagecode="1033" /></LocalizedNames><LocalizedCollectionNames><LocalizedCollectionName description={quoteattr(plural)} languagecode="1033" /></LocalizedCollectionNames>'
            f'<Descriptions><Description description={quoteattr("EasyWT: " + plural.lower())} languagecode="1033" /></Descriptions><attributes>{attrs}</attributes>{key}<EntitySetName>{set_name(name)}</EntitySetName>'
            f'<IsDuplicateCheckSupported>0</IsDuplicateCheckSupported><OwnershipTypeMask>{"UserOwned" if owned else "OrgOwned"}</OwnershipTypeMask><IsAuditEnabled>1</IsAuditEnabled><IsActivity>0</IsActivity><IsCustomizable>1</IsCustomizable><IsRenameable>1</IsRenameable>'
            f"<CanCreateAttributes>1</CanCreateAttributes><CanCreateForms>1</CanCreateForms><CanCreateViews>1</CanCreateViews><ChangeTrackingEnabled>1</ChangeTrackingEnabled><IntroducedVersion>{FIRST}</IntroducedVersion></entity>")
    return f'<Entity {XSI}><Name LocalizedName={quoteattr(label)} OriginalName={quoteattr(label)}>{name}</Name><EntityInfo>{info}</EntityInfo><FormXml /><SavedQueries /></Entity>'

def set_name(n): return n + ("es" if n.endswith(("s", "ch")) else "s") if not n.endswith("y") else n[:-1] + "ies"

def view(name, d):
    cols = ["ewt_name"] + [c for c, v in d[4].items() if v[1][0] != "m" and c != "ewt_lockstamp"][:7]
    cells = "".join(f'<cell name="{c}" width="150" />' for c in cols); attrs = "".join(f'<attribute name="{c}" />' for c in cols); q = gid("view:" + name)
    return (f'<savedqueries {XSI}><savedquery><IsCustomizable>1</IsCustomizable><CanBeDeleted>0</CanBeDeleted><isquickfindquery>0</isquickfindquery><isprivate>0</isprivate><isdefault>1</isdefault><savedqueryid>{{{q}}}</savedqueryid>'
            f'<layoutxml><grid name="resultset" jump="ewt_name" select="1" icon="1" preview="1"><row name="result" id="{name}id">{cells}</row></grid></layoutxml><querytype>0</querytype>'
            f'<fetchxml><fetch version="1.0" mapping="logical"><entity name="{name}"><attribute name="{name}id" />{attrs}<order attribute="ewt_name" descending="false" /><filter type="and"><condition attribute="statecode" operator="eq" value="0" /></filter></entity></fetch></fetchxml>'
            f'<IntroducedVersion>{FIRST}</IntroducedVersion><LocalizedNames><LocalizedName description={quoteattr("Active " + d[1])} languagecode="1033" /></LocalizedNames></savedquery></savedqueries>')

def relationships():
    out = {}
    for t, d in TABLES.items():
        for c, (label, spec) in d[4].items():
            if not spec.startswith("l:"): continue
            target = spec[2:].rstrip("!")
            # Records under a certificate cannot be removed by deleting it: tax history has to stay.
            out.setdefault(target, []).append(
                f'<EntityRelationship Name="{t}_{c}"><EntityRelationshipType>OneToMany</EntityRelationshipType><IsCustomizable>1</IsCustomizable><IntroducedVersion>{FIRST}</IntroducedVersion><IsHierarchical>0</IsHierarchical>'
                f"<ReferencingEntityName>{t}</ReferencingEntityName><ReferencedEntityName>{'SystemUser' if target == 'systemuser' else target}</ReferencedEntityName><CascadeAssign>NoCascade</CascadeAssign><CascadeDelete>Restrict</CascadeDelete><CascadeReparent>NoCascade</CascadeReparent><CascadeShare>NoCascade</CascadeShare><CascadeUnshare>NoCascade</CascadeUnshare>"
                f"<ReferencingAttributeName>{c}</ReferencingAttributeName><RelationshipDescription><Descriptions><Description description={quoteattr(label)} languagecode=\"1033\" /></Descriptions></RelationshipDescription>"
                f'<EntityRelationshipRoles><EntityRelationshipRole><NavPaneDisplayOption>UseCollectionName</NavPaneDisplayOption><NavPaneArea>Details</NavPaneArea><NavPaneOrder>10000</NavPaneOrder><NavigationPropertyName>{c}</NavigationPropertyName><RelationshipRoleType>1</RelationshipRoleType></EntityRelationshipRole>'
                f"<EntityRelationshipRole><NavigationPropertyName>{t}_{c}</NavigationPropertyName><RelationshipRoleType>0</RelationshipRoleType></EntityRelationshipRole></EntityRelationshipRoles></EntityRelationship>")
    return out

# ---------- flows ----------
SP, DV, MAIL = "shared_sharepointonline", "shared_commondataserviceforapps", "shared_office365"
ZONE = "Singapore Standard Time"  # the Windows name for UTC+8; the Philippines has no zone of its own
env = lambda n: f"@parameters('{ENV[n][0]} ({n})')"
arg = lambda n: env(n)[1:]  # the same, for use inside a longer expression
ok = lambda n: {n: ["Succeeded"]}
def step(api, op, params, after=None, secret=False):
    x = {"runAfter": after or {}, "type": "OpenApiConnection", "inputs": {"host": {"apiId": f"/providers/Microsoft.PowerApps/apis/{api}", "connectionName": api, "operationId": op}, "parameters": params, "authentication": "@parameters('$authentication')"}}
    if secret: x["runtimeConfiguration"] = {"secureData": {"properties": ["inputs", "outputs"]}}  # tax data stays out of the run history
    return x
act = lambda name, items, after=None, secret=False: step(DV, "PerformUnboundAction", {"actionName": name, **{f"item/{k}": v for k, v in items.items()}}, after, secret)
mail = lambda to, subject, body, after=None: step(MAIL, "SendEmailV2", {"emailMessage/To": to, "emailMessage/Subject": subject, "emailMessage/Body": body, "emailMessage/Importance": "Normal"}, after, True)

def definition(trigger, actions, person=False):
    """Wraps a flow. person: it runs with the connections of the person using the app, so SharePoint applies that person's own access."""
    text = json.dumps([trigger, actions]); name, body = trigger
    used = [n for n in ENV if f"({n})'" in text]
    parameters = {"$connections": {"defaultValue": {}, "type": "Object"}, "$authentication": {"defaultValue": {}, "type": "SecureObject"}, **{f"{ENV[n][0]} ({n})": {"defaultValue": "", "type": "String", "metadata": {"schemaName": n, "description": ENV[n][1]}} for n in used}}
    refs = {api: {"runtimeSource": "invoker" if person else "embedded", "connection": {"connectionReferenceLogicalName": ref}, "api": {"name": api}} for ref, (_, api) in CONNECTIONS.items() if f'"{api}"' in text}
    return {"properties": {"connectionReferences": refs, "definition": {"$schema": "https://schema.management.azure.com/providers/Microsoft.Logic/schemas/2016-06-01/workflowdefinition.json#", "contentVersion": "1.0.0.0", "parameters": parameters, "triggers": {name: body}, "actions": actions}}, "schemaVersion": "1.0.0.0"}

def app_trigger(*inputs):
    """Inputs the app passes: (key, title, help, required). The key "file" is a file, the others are text."""
    def field(key, title, help_):
        if key == "file": return {"title": title, "type": "object", "x-ms-dynamically-added": True, "description": help_, "x-ms-content-hint": "FILE", "properties": {"name": {"type": "string"}, "contentBytes": {"type": "string", "format": "byte"}}}
        return {"title": title, "type": "string", "x-ms-dynamically-added": True, "description": help_, "x-ms-content-hint": "TEXT"}
    return "manual", {"type": "Request", "kind": "PowerAppV2", "inputs": {"schema": {"type": "object", "properties": {k: field(k, t, h) for k, t, h, _ in inputs}, "required": [k for k, _, _, must in inputs if must]}}}

def reply(after, secret=False, **values):
    x = {"runAfter": after, "type": "Response", "kind": "PowerApp", "inputs": {"statusCode": 200, "body": values, "schema": {"type": "object", "properties": {k: {"title": k, "x-ms-dynamically-added": True, "type": "string"} for k in values}, "additionalProperties": {}}}}
    if secret: x["runtimeConfiguration"] = {"secureData": {"properties": ["inputs"]}}
    return x

def every(frequency, interval, **more): return "Schedule", {"type": "Recurrence", "recurrence": {"frequency": frequency, "interval": interval, "timeZone": ZONE, **more}}

def intake(folder, model, support):
    """Watches one folder: hash, register, read, save. A prompt reads 2307s, an AI Builder model reads support forms. Any failure is shown on the Intake screen."""
    mime = "@if(endsWith(toLower(triggerBody()?['{FilenameWithExtension}']), '.pdf'), 'application/pdf', if(endsWith(toLower(triggerBody()?['{FilenameWithExtension}']), '.png'), 'image/png', 'image/jpeg'))"
    register = {"FileName": "@triggerBody()?['{FilenameWithExtension}']", "FileHash": "@outputs('Get_file_hash')?['body/Hash']", "DocumentUrl": "@triggerBody()?['{Link}']", "UploadedByEmail": "@triggerBody()?['Author']?['Email']", "IsSupportForm": support}
    if support:
        read = step(DV, "aibuilderpredict_formsprocessing", {"recordId": env(model), "item/requestv2/mimeType": mime, "item/requestv2/base64Encoded": "@body('Get_file_content')"}, None, True)
        result = {"labels": "@outputs('Read_document')?['body/responsev2/predictionOutput/labels']", "tables": "@outputs('Read_document')?['body/responsev2/predictionOutput/tables']"}
    else:
        # The input of the prompt must be named "Document input". Its answer is the JSON text itself.
        read = step(DV, "aibuilderpredict_customprompt", {"recordId": env(model), "item/requestv2/Document_20input/base64Encoded": "@body('Get_file_content')"}, None, True)
        result = "@outputs('Read_document')?['body/responsev2/predictionOutput/text']"
    process = {
        "Get_file_content": step(SP, "GetFileContent", {"dataset": env("ewt_ScanSite"), "id": "@triggerBody()?['{Identifier}']", "inferContentType": True}, None, True),
        "Get_file_hash": act("ewt_GetFileHash", {"Content": "@base64(body('Get_file_content'))"}, ok("Get_file_content"), True),
        "Register": act("ewt_RegisterDocument", register, ok("Get_file_hash")),
        # Two first scans of a month can compete for the first number. The one that lost tries again.
        "Register_again": act("ewt_RegisterDocument", register, {"Register": ["Failed", "TimedOut"]}),
        "Registration": {"runAfter": {"Register_again": ["Succeeded", "Skipped"]}, "type": "Compose", "inputs": "@coalesce(body('Register_again'), body('Register'))"},
        "If_not_duplicate": {"runAfter": ok("Registration"), "type": "If", "expression": {"equals": ["@outputs('Registration')?['IsDuplicate']", False]}, "else": {"actions": {}}, "actions": {
            "Read_document": read,
            "Reading": {"runAfter": ok("Read_document"), "type": "Compose", "inputs": result, "runtimeConfiguration": {"secureData": {"properties": ["inputs"]}}},
            "Save_reading": act("ewt_SaveReading", {"IntakeFileId": "@outputs('Registration')?['IntakeFileId']", "PredictionJson": "@string(outputs('Reading'))"}, ok("Reading"), True)}},
    }
    detail = "@coalesce(" + ", ".join(f"body('{n}')?['error']?['message']" for n in ("Save_reading", "Read_document", "Register_again", "Get_file_hash")) + ", 'The file could not be processed. Open the flow run for details.')"
    actions = {
        "Process": {"runAfter": {}, "type": "Scope", "actions": process},
        "Report_failure": act("ewt_ReportFailure", {"FileName": register["FileName"], "DocumentUrl": register["DocumentUrl"], "Detail": detail, "IsSupportForm": support}, {"Process": ["Failed", "TimedOut"]}),
        "If_someone_to_tell": {"runAfter": ok("Report_failure"), "type": "If", "expression": {"not": {"equals": ["@coalesce(body('Report_failure')?['NotifyEmails'], '')", ""]}}, "else": {"actions": {}}, "actions": {
            "Tell_admins": mail("@body('Report_failure')?['NotifyEmails']", "EasyWT: a scanned file could not be read", "<p>@{replace(replace(string(triggerBody()?['{FilenameWithExtension}']), '&', '&amp;'), '<', '&lt;')} could not be read. The reason is on the Intake screen in EasyWT.</p>")}},
        # Not after a skipped Report_failure: that means the file was processed.
        "Mark_run_failed": {"runAfter": {"Report_failure": ["Succeeded", "Failed", "TimedOut"], "If_someone_to_tell": ["Succeeded", "Failed", "TimedOut", "Skipped"]}, "type": "Terminate", "inputs": {"runStatus": "Failed", "runError": {"message": "The file could not be processed."}}},
    }
    trigger = {"recurrence": {"frequency": "Minute", "interval": 1}, "splitOn": "@triggerOutputs()?['body/value']", "type": "OpenApiConnection", "inputs": {"host": {"apiId": f"/providers/Microsoft.PowerApps/apis/{SP}", "connectionName": SP, "operationId": "GetOnNewFileItems"}, "parameters": {"dataset": env("ewt_ScanSite"), "table": env("ewt_ScanLibrary"), "folderPath": env(folder)}, "authentication": "@parameters('$authentication')"}}
    return definition(("When_a_file_is_added", trigger), actions)

def read_file():
    """The app cannot turn a chosen file into text by itself. This returns it, and the app then calls the import action as the person using it."""
    return definition(app_trigger(("file", "File", "The file to read", True)), {"Reply": reply({}, True, content="@triggerBody()?['file']?['contentBytes']")}, person=True)

def save_file():
    """Puts an upload, a SAWT file or an Excel export in SharePoint and returns its link."""
    t = lambda k: f"triggerBody()?['{k}']"
    # Uploads and exports get the time in front, so a file never replaces another. A SAWT name already holds its version.
    name = f"@if(equals({t('text')}, 'sawt'), {t('text_1')}, concat(convertFromUtc(utcNow(), '{ZONE}', 'yyyyMMdd-HHmmss'), ' ', {t('text_1')}))"
    folder = f"@if(equals({t('text')}, '2307'), {arg('ewt_Folder2307')}, if(equals({t('text')}, 'support'), {arg('ewt_FolderSupport')}, {arg('ewt_FolderFiles')}))"
    path = "concat(outputs('Folder'), '/', outputs('Name'))"
    # A SAWT file comes as plain text. An Excel export comes as Base64, and an upload as a file.
    content = f"if(equals({t('text')}, 'sawt'), base64(coalesce({t('text_2')}, '')), if(empty({t('text_2')}), {t('file')}?['contentBytes'], {t('text_2')}))"
    return definition(app_trigger(("text", "Kind", "2307, support, sawt or export", True), ("text_1", "Name", "File name with its extension", True), ("text_2", "Content", "Content of a file made by EasyWT: Base64, or plain text for SAWT", False), ("file", "File", "A file chosen in the app", False)), {
        "Name": {"runAfter": {}, "type": "Compose", "inputs": name}, "Folder": {"runAfter": ok("Name"), "type": "Compose", "inputs": folder},
        "Create_file": step(SP, "CreateFile", {"dataset": env("ewt_ScanSite"), "folderPath": "@outputs('Folder')", "name": "@outputs('Name')", "body": f"@base64ToBinary({content})"}, ok("Folder"), True),
        # The same SAWT version may already be there from an earlier download.
        "Find_file": step(SP, "GetFileMetadataByPath", {"dataset": env("ewt_ScanSite"), "path": f"@{path}"}, {"Create_file": ["Succeeded", "Failed"]}),
        "Reply": reply(ok("Find_file"), link=f"@concat({arg('ewt_ScanSite')}, replace(encodeUriComponent({path}), '%2F', '/'))")}, person=True)

PATH = lambda url: f"decodeUriComponent(substring(first(split({url}, '?')), length({arg('ewt_ScanSite')})))"
IN_SITE = lambda url: {"startsWith": [f"@toLower({url})", f"@concat(toLower({arg('ewt_ScanSite')}), '/')"]}

def get_scan():
    """Returns a scan so the app can show it beside the checks. SharePoint decides whether this person may open it."""
    url = "triggerBody()?['text']"; low = f"toLower(first(split({url}, '?')))"
    mime = f"if(endsWith({low}, '.pdf'), 'application/pdf', if(endsWith({low}, '.png'), 'image/png', 'image/jpeg'))"
    return definition(app_trigger(("text", "Link", "The document link of a certificate or support form", True)), {
        "If_in_our_site": {"runAfter": {}, "type": "If", "expression": IN_SITE(url), "actions": {}, "else": {"actions": {"Stop": {"runAfter": {}, "type": "Terminate", "inputs": {"runStatus": "Failed", "runError": {"message": "This document is not in the EasyWT site."}}}}}},
        "Get_content": step(SP, "GetFileContentByPath", {"dataset": env("ewt_ScanSite"), "path": f"@{PATH(url)}", "inferContentType": True}, ok("If_in_our_site"), True),
        "Reply": reply(ok("Get_content"), True, content=f"@concat('data:', {mime}, ';base64,', base64(body('Get_content')))")}, person=True)

def agent_flow(inputs, actions, answer):
    """A tool of the assistant. It runs with the connections of the person asking, so it can never do more than that person. Errors go back as text the assistant can pass on."""
    shown = lambda k, t, h: {"title": t, "description": h, "type": "string", "x-ms-content-hint": "TEXT", "x-ms-dynamically-added": True}
    trigger = {"type": "Request", "kind": "Skills", "inputs": {"schema": {"type": "object", "properties": {k: shown(k, t, h) for k, t, h, _ in inputs}, "required": [k for k, _, _, must in inputs if must]}}}
    def respond(after, text): return {"runAfter": after, "type": "Response", "kind": "Skills", "inputs": {"statusCode": 200, "body": {"answer": text}, "schema": {"type": "object", "properties": {"answer": {"title": "answer", "type": "string", "x-ms-content-hint": "TEXT", "x-ms-dynamically-added": True}}, "additionalProperties": {}}}, "runtimeConfiguration": {"secureData": {"properties": ["inputs"]}}}
    calls = [n for n, a in actions.items() if a["type"] == "OpenApiConnection"]
    problem = "@concat('Error: ', coalesce(" + ", ".join(f"body('{n}')?['error']?['message']" for n in calls) + ", 'The request could not be completed.'))"
    # The plain step gets no sign-in for the person asking (401). This one names the environment and does; it does not accept "current".
    for a in actions.values():
        if a["type"] == "OpenApiConnection" and a["inputs"]["host"]["operationId"] == "PerformUnboundAction":
            a["inputs"]["host"]["operationId"] = "PerformUnboundActionWithOrganization"; a["inputs"]["parameters"] = {"organization": env("ewt_DataverseUrl"), **a["inputs"]["parameters"]}
    # Copilot Studio only accepts a workflow whose trigger is named "manual".
    return definition(("manual", trigger), {
        "Work": {"runAfter": {}, "type": "Scope", "actions": actions}, "Respond_to_the_agent": respond(ok("Work"), answer), "Respond_with_the_problem": respond({"Work": ["Failed", "TimedOut"]}, problem)}, person=True)

asked = lambda k: f"trim(coalesce(triggerBody()?['{k}'], ''))"
number = lambda k: f"int(if(empty({asked(k)}), '0', {asked(k)}))"
MANILA = f"convertFromUtc(utcNow(), '{ZONE}', 'yyyy-MM-dd')"

def agent_overview():
    return agent_flow([("text", "Year", "Year to count, for example 2026. Leave empty for this year.", False)], {
        "Access": act("ewt_GetMyAccess", {}), "Counts": act("ewt_GetDashboard", {"Year": f"@int(if(empty({asked('text')}), substring({MANILA}, 0, 4), {asked('text')}))"}, ok("Access"), True)},
        f"@concat('{{\"today\":\"', {MANILA}, '\",\"yourRoles\":\"', body('Access')?['Roles'], '\",\"counts\":', body('Counts')?['Json'], '}}')")

def agent_find():
    fields = [("text", "Search", "A control number such as 0126-00001, or part of a customer (payor) name.", False),
              ("text_1", "Status", "One of: Mine, Extracting, Needs review, Tax Approver, Tax Sr. Manager, Controller, Completed, With AR/AP. Mine means waiting for the person asking.", False),
              ("text_2", "Validation", "One of: Valid, Provisional, Invalid.", False), ("text_3", "From", "First scan date, yyyy-MM-dd.", False), ("text_4", "To", "Last scan date, yyyy-MM-dd. At most one year after From.", False)]
    return agent_flow(fields, {"Find": act("ewt_FindCertificates", {t: f"@{asked(k)}" for k, t, _, _ in fields}, None, True)}, "@body('Find')?['Json']")

def agent_explain():
    return agent_flow([("text", "Control number", "The control number, such as 0126-00001.", True)], {"Explain": act("ewt_ExplainCertificate", {"ControlNumber": f"@{asked('text')}"}, None, True)}, "@body('Explain')?['Json']")

def agent_report():
    """Builds the Excel file, saves it in SharePoint as the person asking and answers with the link. The assistant never receives the rows."""
    usual = "controlNumber,payorName,atc,taxBase,taxWithheld,validation,status,extractDate"
    options = {"year": f"@{number('text_1')}", "quarter": f"@{number('text_2')}", "from": f"@{asked('text_3')}", "to": f"@{asked('text_4')}", "dateColumn": f"@if(empty({asked('text_5')}), 'extractDate', {asked('text_5')})",
               "columns": f"@split(replace(if(empty({asked('text_6')}), '{usual}', {asked('text_6')}), ' ', ''), ',')"}
    name = f"concat(convertFromUtc(utcNow(), '{ZONE}', 'yyyyMMdd-HHmmss'), ' ', body('Build')?['FileName'])"
    return agent_flow([
        ("text", "Report", "One of: recon (Oracle recon of a quarter), support (support form summary of a quarter), validity (valid and provisional certificates of a period), custom (chosen columns for a period).", True),
        ("text_1", "Year", "For recon and support: the year, for example 2026.", False), ("text_2", "Quarter", "For recon and support: 1, 2, 3 or 4.", False),
        ("text_3", "From", "For validity and custom: first date, yyyy-MM-dd.", False), ("text_4", "To", "For validity and custom: last date, yyyy-MM-dd. At most one year after From.", False),
        ("text_5", "Date used", "For custom: extractDate, periodTo, a1Date, a2Date, a3Date, completedDate or rejectedDate. Empty means extractDate.", False),
        ("text_6", "Columns", "For custom, separated by commas: controlNumber, payorName, payorTin, nature, atc, rate, taxBase, taxWithheld, validation, status, extractDate, periodTo, a1Date, a2Date, a3Date, completedDate, rejectedDate. Empty means the usual columns.", False)], {
        "Options": {"runAfter": {}, "type": "Compose", "inputs": options},
        "Build": act("ewt_ExportReport", {"Report": f"@toLower({asked('text')})", "OptionsJson": "@string(outputs('Options'))"}, ok("Options"), True),
        "Name": {"runAfter": ok("Build"), "type": "Compose", "inputs": f"@{name}"},
        "Save": step(SP, "CreateFile", {"dataset": env("ewt_ScanSite"), "folderPath": env("ewt_FolderFiles"), "name": "@outputs('Name')", "body": "@base64ToBinary(body('Build')?['Content'])"}, ok("Name"), True)},
        f"@concat('{{\"file\":\"', outputs('Name'), '\",\"rows\":', string(body('Build')?['RowCount']), ',\"link\":\"', {arg('ewt_ScanSite')}, replace(encodeUriComponent(concat({arg('ewt_FolderFiles')}, '/', outputs('Name'))), '%2F', '/'), '\"}}')")

def daily_summary():
    """One email per person with something waiting, on weekday mornings. Dataverse decides who gets one and what it says."""
    return definition(every("Week", 1, schedule={"hours": ["7"], "minutes": [45], "weekDays": ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday"]}), {
        "Get_summary": act("ewt_GetDailySummary", {}, None, True),
        "For_each_person": {"runAfter": ok("Get_summary"), "type": "Foreach", "foreach": "@json(body('Get_summary')?['Json'])", "actions": {"Send": mail("@items('For_each_person')?['to']", "@items('For_each_person')?['subject']", "@items('For_each_person')?['body']")}}})

def quarterly_archive():
    """Copies the scans of certificates completed in the last quarter. It never moves or deletes the original."""
    now = f"convertFromUtc(utcNow(), '{ZONE}')"; start = f"addToTime(startOfMonth({now}), mul(-1, mod(sub(int(formatDateTime({now}, 'MM')), 1), 3)), 'Month')"
    utc = lambda x: f"convertToUtc({x}, '{ZONE}', 'yyyy-MM-ddTHH:mm:ssZ')"
    completed = OPTION_BASE + CHOICES["ewt_stage"][1].index("Completed")
    when = lambda p: f"{p}ewt_stage eq {completed} and {p}ewt_lastactivityon ge @{{outputs('From')}} and {p}ewt_lastactivityon lt @{{outputs('Until')}}"
    def rows(table, params, after):
        x = step(DV, "ListRecords", {"entityName": table, **params}, ok(after)); x["runtimeConfiguration"] = {"paginationPolicy": {"minimumItemCount": 100000}}; return x
    def copy(each, source, after, number, kind):
        url = f"items('{each}')?['ewt_documenturl']"; x = each.split("_")[-1]
        name = f"concat(outputs('Label'), ' ', {number}, ' {kind} ', last(split({PATH(url)}, '/')))"
        # A copy that is already there is left alone, so the flow can be run again.
        return {"runAfter": after, "type": "Foreach", "foreach": f"@outputs('{source}')?['body/value']", "runtimeConfiguration": {"concurrency": {"repetitions": 5}}, "actions": {
            f"If_scan_{x}": {"runAfter": {}, "type": "If", "expression": IN_SITE(f"coalesce({url}, '')"), "else": {"actions": {}}, "actions": {
                f"Look_{x}": step(SP, "GetFileMetadataByPath", {"dataset": env("ewt_ScanSite"), "path": f"@concat({arg('ewt_FolderArchive')}, '/', {name})"}),
                f"Get_{x}": step(SP, "GetFileContentByPath", {"dataset": env("ewt_ScanSite"), "path": f"@{PATH(url)}", "inferContentType": True}, {f"Look_{x}": ["Failed"]}, True),
                f"Copy_{x}": step(SP, "CreateFile", {"dataset": env("ewt_ScanSite"), "folderPath": env("ewt_FolderArchive"), "name": f"@{name}", "body": f"@body('Get_{x}')"}, ok(f"Get_{x}"), True)}}}}
    return definition(every("Month", 3, startTime="2027-01-05T02:00:00"), {
        "Until": {"runAfter": {}, "type": "Compose", "inputs": f"@{utc(start)}"}, "From": {"runAfter": ok("Until"), "type": "Compose", "inputs": f"@{utc(f'addToTime({start}, -3, {chr(39)}Month{chr(39)})')}"},
        "Label": {"runAfter": ok("From"), "type": "Compose", "inputs": f"@formatDateTime(addToTime({start}, -3, 'Month'), 'yyyy-MM')"},
        "List_certificates": rows("ewt_certificates", {"$select": "ewt_name,ewt_documenturl", "$filter": when("")}, "Label"),
        "List_support_forms": rows("ewt_supportforms", {"$select": "ewt_name,ewt_documenturl", "$expand": "ewt_certificateid($select=ewt_name)", "$filter": when("ewt_certificateid/")}, "List_certificates"),
        "For_each_certificate": copy("For_each_certificate", "List_certificates", ok("List_support_forms"), "items('For_each_certificate')?['ewt_name']", "2307"),
        "For_each_form": copy("For_each_form", "List_support_forms", ok("List_support_forms"), "items('For_each_form')?['ewt_certificateid']?['ewt_name']", "support")})

def write_flows():
    for name, make in FLOWS.items():
        g = gid("flow:" + name).upper(); f = f"{name.replace(' ', '')}-{g}.json"
        p = SRC / "Workflows" / f; p.parent.mkdir(parents=True, exist_ok=True); p.write_text(json.dumps(make(), indent=2), encoding="utf-8")
        # Imported switched off: it needs connections, settings and a trained model first.
        write(f"Workflows/{f}.data.xml", f'<Workflow WorkflowId="{{{g.lower()}}}" Name="{name}" {XSI}><JsonFileName>/Workflows/{f}</JsonFileName><Type>1</Type><Subprocess>0</Subprocess><Category>5</Category><Mode>0</Mode><Scope>4</Scope><OnDemand>0</OnDemand><TriggerOnCreate>0</TriggerOnCreate><TriggerOnDelete>0</TriggerOnDelete><AsyncAutodelete>0</AsyncAutodelete><SyncWorkflowLogOnFailure>0</SyncWorkflowLogOnFailure><StateCode>0</StateCode><StatusCode>1</StatusCode><RunAs>1</RunAs><IsTransacted>1</IsTransacted><IntroducedVersion>1.1.0.0</IntroducedVersion><IsCustomizable>1</IsCustomizable><BusinessProcessType>0</BusinessProcessType><IsCustomProcessingStepAllowedForOtherPublishers>1</IsCustomProcessingStepAllowedForOtherPublishers><ModernFlowType>{int(name.startswith('EasyWT Agent '))}</ModernFlowType><PrimaryEntity>none</PrimaryEntity><LocalizedNames><LocalizedName languagecode="1033" description="{name}" /></LocalizedNames></Workflow>')
    for n, (label, text) in ENV.items():
        lab = lambda tag, t: f'<{tag} default={quoteattr(t)}><label description={quoteattr(t)} languagecode="1033" /></{tag}>'
        write(f"environmentvariabledefinitions/{n}/environmentvariabledefinition.xml", f'<environmentvariabledefinition schemaname="{n}">{lab("description", text)}{lab("displayname", label)}<introducedversion>1.1.0.0</introducedversion><iscustomizable>1</iscustomizable><isrequired>0</isrequired><secretstore>0</secretstore><type>100000000</type></environmentvariabledefinition>')

# ---------- assistant ----------
BOT = "ewt_EasyWTAssistant"
TOOLS = {  # flow -> (component name, name, when to use it). The names appear in agent/instructions.md.
    "EasyWT Agent Get overview": ("GetOverview", "Get overview", "Returns today's date in the Philippines, the EasyWT roles of the person asking, and certificate counts for a year: loaded, valid, provisional, invalid, rejected, completed, per month and waiting per level. Read only."),
    "EasyWT Agent Find certificates": ("FindCertificates", "Find certificates", "Finds 2307 certificates by control number, customer name, status, validation result or scan date. Returns the full count, the total tax withheld and up to 20 certificates, oldest first. Use status Mine for what is waiting for the person asking. Read only."),
    "EasyWT Agent Explain certificate": ("ExplainCertificate", "Explain certificate", "Explains one certificate by control number: status, next step, whether the person asking may decide on it, failed checks with how to fix each one, amounts, SAWT quarter and history. Read only."),
    "EasyWT Agent Prepare report": ("PrepareReport", "Prepare report", "Builds an Excel report, saves it in SharePoint and returns its link and number of rows. Use it only when the person asked for a report or an Excel file. It changes no certificate."),
}
STARTERS = {"What is waiting for me?": "What is waiting for me?", "Why did a certificate fail?": "Why did a certificate fail its checks, and how do I fix it?", "How are we doing this year?": "How many certificates are loaded, valid, provisional and completed this year?", "Prepare a report": "Prepare an Excel report of valid and provisional certificates."}

def write_agent():
    """The assistant on the GitHub Copilot harness. Its only tools are the four read-only flows; web search, code and memory are off."""
    order = lambda *keys: {"Elements": [{"PropertyName": k} for k in keys]}
    text = (ROOT / "agent/instructions.md").read_text(encoding="utf-8").strip()
    for _, name, _ in TOOLS.values():
        if f"**{name}**" not in text: raise SystemExit(f"agent/instructions.md does not explain {name}")
    if set(TOOLS) != {n for n in FLOWS if n.startswith("EasyWT Agent")}: raise SystemExit("The assistant's tools and flows differ")
    settings = {"$kind": "AgentSettings", "model": {"$kind": "ModelConfig", "series": MODEL}, "instructions": {"$kind": "Instructions", "segments": [{"$kind": "StaticSegment", "value": text}]},
                "greetingText": "Hello. Ask me about certificate status, failed checks or reports. I cannot approve, reject or edit.",
                "conversationStarters": [{"$kind": "ConversationStarter", "title": k, "text": v} for k, v in STARTERS.items()],
                "enableMemory": False, "enableCodeInterpreter": False, "enableTaskAgents": False, "enableProactiveness": False, "web": {"$kind": "WebSettings", "enableWebSearch": False}}
    write(f"bots/{BOT}/configuration.json", json.dumps({"$kind": "BotConfiguration", "channels": [{"$kind": "ChannelDefinition", "id": "MsTeams", "channelId": "MsTeams"}], "recognizer": {"$kind": "CLICopilotRecognizer"}, "agentSettings": settings, "authoringModel": "CliCopilot", "syntax": order("authoringModel", "recognizer", "agentSettings")}, indent=2))
    write(f"bots/{BOT}/bot.xml", f'<bot schemaname="{BOT}"><authenticationmode>2</authenticationmode><authenticationtrigger>1</authenticationtrigger><iconbase64></iconbase64><iscustomizable>0</iscustomizable><language>1033</language><name>EasyWT Assistant</name><runtimeprovider>0</runtimeprovider><template>cliagent-1.0.0</template><timezoneruleversionnumber>4</timezoneruleversionnumber></bot>')
    links = ""
    for flow, (key, name, use) in TOOLS.items():
        d = FLOWS[flow]()["properties"]["definition"]; schema = f"{BOT}.tool.{key}"; q = json.dumps  # a JSON string is also valid YAML
        fields = next(iter(d["triggers"].values()))["inputs"]["schema"]["properties"]
        lines = ["kind: WorkflowTool", f"workflowId: {gid('flow:' + flow)}"] + (["toolInputs:"] if fields else [])
        for k, v in fields.items(): lines += [f"  - name: {k}", f"    displayName: {q(v['title'])}", f"    description: {q(v['description'])}"]
        lines += ["toolOutputs:", "  - name: answer", "    displayName: answer", "connectionProperties:", "  $kind: ConnectionProperties", "  diagnostics:", "  mode: Invoker"] # without this and ModernFlowType 1 the assistant does not see the tool
        write(f"botcomponents/{schema}/data", "\n".join(lines) + "\n")
        write(f"botcomponents/{schema}/botcomponent.xml", f'<botcomponent schemaname="{schema}"><componenttype>9</componenttype><description>{escape(use)}</description><iscustomizable>0</iscustomizable><name>{name}</name><parentbotid><schemaname>{BOT}</schemaname></parentbotid><statecode>0</statecode><statuscode>1</statuscode></botcomponent>')
        links += f'<botcomponent_workflow botcomponentid.schemaname="{schema}" workflowid.workflowid="{gid("flow:" + flow)}"><iscustomizable>1</iscustomizable></botcomponent_workflow>'
    write("Assets/botcomponent_workflowset.xml", f"<botcomponent_workflowset>{links}</botcomponent_workflowset>")

def privileges(role):
    p = {}
    for t, d in TABLES.items():
        group = d[6]
        if group == "own":
            if role != "Service":
                for v in ("Read", "Create", "Write", "Delete", "Append", "AppendTo"): p[f"prv{v}{t}"] = "Basic"
            continue
        p[f"prvRead{t}"] = p[f"prvAppendTo{t}"] = "Global"
        # Certificates and their records are read-only for everyone: only the Custom APIs change them.
        if (role == "Admin" and group == "ref") or (role == "Service" and group == "flow"):
            for v in ("Create", "Write", "Append"): p[f"prv{v}{t}"] = "Global"
        if role == "Super Admin": p.pop(f"prvAppendTo{t}")
    return p

def check_flow(name, d):
    """Balanced expressions, and every step that is named must exist."""
    text = json.dumps(d["actions"]); found = set()
    def walk(actions):
        for k, a in actions.items():
            if set(a.get("runAfter", {})) - set(actions): raise SystemExit(f"{name}: {k} waits for a step that does not exist")
            found.add(k); walk(a.get("actions", {})); walk(a.get("else", {}).get("actions", {}))
    walk(d["actions"])
    for fn, target in re.findall(r"(outputs|body|items)\('(\w+)'\)", text):
        if target not in found: raise SystemExit(f"{name}: {fn}('{target}') does not exist")
    def strings(x):
        if isinstance(x, str): yield x
        elif isinstance(x, dict):
            for v in x.values(): yield from strings(v)
        elif isinstance(x, list):
            for v in x: yield from strings(v)
    for e in strings(d):
        code = re.sub(r"'[^']*'", "", e)
        if "@" in e and (code.count("(") != code.count(")") or code.count("{") != code.count("}") or e.count("'") % 2): raise SystemExit(f"{name}: unbalanced expression {e}")

def check_names():
    """Every ewt_ name and every parameter used in the C# code must exist here."""
    def calls(x):
        if isinstance(x, dict):
            if "actionName" in x: yield x["actionName"], {k[5:] for k in x if k.startswith("item/")}
            for v in x.values(): yield from calls(v)
    for name, make in FLOWS.items():
        for api, sent in calls(make()):
            if sent != set(APIS[api][2]): raise SystemExit(f"{name} sends {sorted(sent)} to {api}")
        check_flow(name, make()["properties"]["definition"])
        reached = set(re.findall(r"\bewt_[A-Z]\w+", json.dumps(make()["properties"]["definition"]["actions"]))) & set(APIS)
        if name.startswith("EasyWT Agent") and not reached <= AGENT_MAY_CALL: raise SystemExit(f"{name} may not call {sorted(reached - AGENT_MAY_CALL)}")
    known = set(TABLES) | {c for d in TABLES.values() for c in d[4]} | {t + "id" for t in TABLES} | {"ewt_name"} | set(APIS)
    code = "\n".join(f.read_text() for f in sorted((ROOT / "src/plugins").glob("*.cs")))
    missing = set(re.findall(r"\bewt_[A-Za-z0-9_]+", code)) - known
    if missing: raise SystemExit(f"C# uses unknown names: {sorted(missing)}")
    for i in range(len(ROLES)):
        if role_id(i) not in code: raise SystemExit(f"Role id for {ROLES[i]} is missing in C#")
    enums = dict(re.findall(r"public enum (\w+) \{ ([^}]+) \}", code + "\n" + "\n".join(f.read_text() for f in (ROOT / "src/rules").glob("*.cs"))))
    for choice, enum in {"ewt_stage": "Stage", "ewt_validation": "ValidationStatus", "ewt_action": "ActionType", "ewt_periodmatch": "PeriodMatch", "ewt_intakestatus": "IntakeStatus", "ewt_reconresult": "ReconResult"}.items():
        if len(enums[enum].split(",")) != len(CHOICES[choice][1]): raise SystemExit(f"{choice} does not match {enum}")
    for api, (cls, _, ins, outs) in APIS.items():
        body = re.search(rf"class {cls} : \w+(.*?)(?=public (?:sealed|abstract) class|\Z)", code, re.S)
        if not body: raise SystemExit(f"No class for {api}")
        text = body[1] + (re.search(r"class StageAction : \w+(.*?)(?=public sealed class)", code, re.S)[1] if re.search(rf"class {cls} : StageAction", code) else "")
        used = set(re.findall(r'(?:Text|Required|Id|OptionalId|Number|Flag)\("(\w+)"\)', text)); back = set(re.findall(r'call\.Return\("(\w+)"', text))
        if used != set(ins) or back != set(outs): raise SystemExit(f"{api}: inputs {used ^ set(ins)}, outputs {back ^ set(outs)}")

def check_roles():
    for r in ROLES:
        for n in privileges(r):
            table = re.sub("^prv[A-Z][a-z]+(?:To)?(?=ewt_)", "", n)
            if TABLES[table][6] in ("txn", "sys") and not n.startswith(("prvRead", "prvAppendTo")): raise SystemExit(f"{r} must not have {n}")

def verify(zip_path):
    """Compares a packed solution with the definitions: the packager drops files it does not recognise."""
    import zipfile
    z = zipfile.ZipFile(zip_path); x = z.read("customizations.xml").decode("utf-8-sig")
    want = {"<Entity>|<Entity ": len(TABLES), "<savedquery>": len(TABLES), "<EntityRelationship ": sum(v[1].startswith("l:") for d in TABLES.values() for v in d[4].values()),
            "<Role ": len(ROLES), "<Workflow ": len(FLOWS), "<connectionreference ": len(CONNECTIONS), "<PluginType ": len(APIS), "<EntityKey>": sum(bool(d[5]) for d in TABLES.values())}
    for tag, n in want.items():
        got = len(re.findall(tag, x))
        if got != n: raise SystemExit(f"{tag}: expected {n}, packed {got}")
    apis = sum(n.endswith("/customapi.xml") for n in z.namelist()); params = sum(n.endswith(("parameter.xml", "property.xml")) for n in z.namelist())
    if apis != len(APIS) or params != sum(len(v[2]) + len(v[3]) for v in APIS.values()): raise SystemExit("Custom APIs are missing from the package")
    if sum(n.endswith("environmentvariabledefinition.xml") for n in z.namelist()) != len(ENV): raise SystemExit("Settings are missing from the package")
    if sum(n.startswith("botcomponents/") and n.endswith("/data") for n in z.namelist()) != len(TOOLS) or f"bots/{BOT}/configuration.json" not in z.namelist() or "Assets/botcomponent_workflowset.xml" not in z.namelist(): raise SystemExit("The assistant is missing from the package")
    if not any(n.endswith(".dll") for n in z.namelist()): raise SystemExit("The plug-in is missing from the package")
    print("Package is complete")

def main():
    check_names(); check_roles()
    if SRC.exists(): shutil.rmtree(SRC)
    for t, d in TABLES.items():
        write(f"Entities/{t}/Entity.xml", entity(t, d)); write(f"Entities/{t}/SavedQueries/{{{gid('view:' + t)}}}.xml", view(t, d))
    for c, (label, opts) in CHOICES.items():
        o = "".join(f'<option value="{OPTION_BASE + i}"><labels><label description={quoteattr(x)} languagecode="1033" /></labels></option>' for i, x in enumerate(opts))
        write(f"OptionSets/{c}.xml", f'<optionset Name="{c}" localizedName={quoteattr(label)} {XSI}><OptionSetType>picklist</OptionSetType><IsGlobal>1</IsGlobal><IntroducedVersion>{FIRST}</IntroducedVersion><IsCustomizable>1</IsCustomizable>{names(label)}<options>{o}</options></optionset>')
    rel = relationships()
    write("Other/Relationships.xml", f"<EntityRelationships {XSI}>" + "".join(re.sub(r"(<EntityRelationship Name=\"[^\"]+\").*", r"\1 />", r) for v in rel.values() for r in v) + "</EntityRelationships>")
    for target, r in rel.items(): write(f"Other/Relationships/{'SystemUser' if target == 'systemuser' else target}.xml", f"<EntityRelationships {XSI}>{''.join(r)}</EntityRelationships>")
    for i, r in enumerate(ROLES):
        rows = "".join(f'<RolePrivilege name="{n}" level="{l}" />' for n, l in sorted(privileges(r).items()))
        write(f"Roles/EasyWT {r.replace('/', '')}.xml", f'<Role id="{{{role_id(i)}}}" name={quoteattr("EasyWT " + r)} {XSI}><IsCustomizable>1</IsCustomizable><IntroducedVersion>{FIRST}</IntroducedVersion><RolePrivileges>{rows}</RolePrivileges></Role>')

    dll = ROOT / "src/plugins/bin/Release/net462/EasyWT.Plugins.dll"
    token = (ROOT / "src/plugins/publickeytoken.txt").read_text().strip()
    full = f"EasyWT.Plugins, Version=1.0.0.0, Culture=neutral, PublicKeyToken={token}"; asm = gid("assembly"); folder = f"PluginAssemblies/EasyWTPlugins-{asm.upper()}"
    types = "".join(f'<PluginType AssemblyQualifiedName="EasyWT.Plugins.{v[0]}, {full}" PluginTypeId="{gid("type:" + v[0])}" Name="EasyWT.Plugins.{v[0]}"><FriendlyName>{gid("friendly:" + v[0])}</FriendlyName></PluginType>' for v in APIS.values())
    write(f"{folder}/EasyWTPlugins.dll.data.xml", f'<PluginAssembly FullName="{full}" PluginAssemblyId="{asm}" CustomizationLevel="1" {XSI}><IsolationMode>2</IsolationMode><SourceType>0</SourceType><IntroducedVersion>{FIRST}</IntroducedVersion><FileName>/{folder}/EasyWTPlugins.dll</FileName><PluginTypes>{types}</PluginTypes></PluginAssembly>')
    shutil.copy(dll, SRC / folder / "EasyWTPlugins.dll")

    lab = lambda tag, t: f'<{tag} default={quoteattr(t)}><label description={quoteattr(t)} languagecode="1033" /></{tag}>'
    for api, (cls, desc, ins, outs) in APIS.items():
        write(f"customapis/{api}/customapi.xml", f'<customapi uniquename="{api}"><allowedcustomprocessingsteptype>0</allowedcustomprocessingsteptype><bindingtype>0</bindingtype><boundentitylogicalname />{lab("description", desc)}{lab("displayname", api[4:])}<executeprivilegename /><iscustomizable>0</iscustomizable><isfunction>0</isfunction><isprivate>0</isprivate><name>{api}</name><plugintypeid><plugintypeid>{gid("type:" + cls)}</plugintypeid></plugintypeid></customapi>')
        for kind, params in (("customapirequestparameter", ins), ("customapiresponseproperty", outs)):
            for n, t in params.items():
                opt = f"<isoptional>{int(t.endswith('?'))}</isoptional>" if kind.endswith("parameter") else ""
                write(f"customapis/{api}/{'customapirequestparameters' if opt else 'customapiresponseproperties'}/{n}/{kind}.xml", f'<{kind} uniquename="{n}">{lab("description", n)}{lab("displayname", n)}<iscustomizable>0</iscustomizable>{opt}<logicalentityname /><name>{api}.{n}</name><type>{API_TYPE[t[0]]}</type></{kind}>')

    roots = [f'<RootComponent type="1" schemaName="{t}" behavior="0" />' for t in TABLES] + [f'<RootComponent type="9" schemaName="{c}" behavior="0" />' for c in CHOICES]
    roots += [f'<RootComponent type="20" id="{{{role_id(i)}}}" behavior="0" />' for i in range(len(ROLES))] + [f'<RootComponent type="91" id="{{{asm}}}" schemaName="{full}" behavior="0" />']
    roots += [f'<RootComponent type="29" id="{{{gid("flow:" + n)}}}" behavior="0" />' for n in FLOWS]
    pub = '<Publisher><UniqueName>EasyWT</UniqueName><LocalizedNames><LocalizedName description="EasyWT" languagecode="1033" /></LocalizedNames><Descriptions /><EMailAddress xsi:nil="true" /><SupportingWebsiteUrl xsi:nil="true" /><CustomizationPrefix>ewt</CustomizationPrefix><CustomizationOptionValuePrefix>25603</CustomizationOptionValuePrefix><Addresses /></Publisher>'
    write("Other/Solution.xml", f'<ImportExportXml version="9.1.0.643" SolutionPackageVersion="9.1" languagecode="1033" generatedBy="CrmLive" {XSI}><SolutionManifest><UniqueName>EasyWT</UniqueName><LocalizedNames><LocalizedName description="EasyWT" languagecode="1033" /></LocalizedNames><Descriptions /><Version>{VERSION}</Version><Managed>0</Managed>{pub}<RootComponents>{"".join(roots)}</RootComponents><MissingDependencies /></SolutionManifest></ImportExportXml>')
    write_flows(); write_agent()
    refs = "".join(f'<connectionreference connectionreferencelogicalname="{n}"><connectionreferencedisplayname>{l}</connectionreferencedisplayname><connectorid>/providers/Microsoft.PowerApps/apis/{a}</connectorid><iscustomizable>1</iscustomizable><promptingbehavior>0</promptingbehavior><statecode>0</statecode><statuscode>1</statuscode></connectionreference>' for n, (l, a) in CONNECTIONS.items())
    write("Other/Customizations.xml", f"<ImportExportXml {XSI}><Entities /><Roles /><Workflows /><FieldSecurityProfiles /><Templates /><EntityMaps /><EntityRelationships /><OrganizationSettings /><optionsets /><CustomControls /><SolutionPluginAssemblies /><EntityDataProviders /><connectionreferences>{refs}</connectionreferences><Languages><Language>1033</Language></Languages></ImportExportXml>")
    print(f"{len(TABLES)} tables, {len(CHOICES)} choices, {len(APIS)} actions, {len(ROLES)} roles, {len(FLOWS)} flows, 1 assistant with {len(TOOLS)} tools")

if __name__ == "__main__":
    import sys
    verify(sys.argv[2]) if sys.argv[1:2] == ["verify"] else main()
