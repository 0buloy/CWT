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
VERSION = "1.2.0.0"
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
    "ewt_SaveReading": ("SaveReading", "Stores the raw AI Builder result of a 2307 or support form", {"IntakeFileId": "s", "PredictionJson": "s"}, {"Result": "s"}),
    "ewt_ReportFailure": ("ReportFailure", "Marks a file that could not be processed", {"FileName": "s", "DocumentUrl": "s", "Detail": "s", "IsSupportForm": "b"}, {"NotifyEmails": "s"}),
    "ewt_GetMyAccess": ("GetMyAccess", "Returns the EasyWT roles of the person using the app", {}, {"Roles": "s", "UserId": "s"}),
    "ewt_GetDashboard": ("GetDashboard", "Counts certificates for the dashboard", {"Year": "i"}, {"Json": "s"}),
    "ewt_ImportOracleReport": ("ImportOracleReport", "Reads an Oracle CWT report from Excel and reconciles it", {"FileName": "s", "Content": "s", "Year": "i", "Quarter": "i"}, {"ReconBatchId": "s", "Matched": "i", "AmountDifference": "i", "Pending": "i"}),
    "ewt_ExportReport": ("ExportReport", "Builds a report as an Excel file", {"Report": "s", "OptionsJson": "s"}, {"FileName": "s", "Content": "s", "RowCount": "i"}),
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
    "ewt_Model2307": ("EasyWT 2307 model", "Id of the published AI Builder model that reads 2307 certificates"),
    "ewt_ModelSupport": ("EasyWT support form model", "Id of the published AI Builder model that reads support forms"),
}
CONNECTIONS = {"ewt_SharePoint": ("EasyWT SharePoint", "shared_sharepointonline"), "ewt_Dataverse": ("EasyWT Dataverse", "shared_commondataserviceforapps")}
FLOWS = {"EasyWT Intake 2307": ("ewt_Folder2307", "ewt_Model2307", False), "EasyWT Intake support form": ("ewt_FolderSupport", "ewt_ModelSupport", True)}

HEAD = '<?xml version="1.0" encoding="utf-8"?>\n'
XSI = 'xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance"'
names = lambda text: f'<displaynames><displayname description={quoteattr(text)} languagecode="1033" /></displaynames>'
FLAGS = "<IsCustomizable>1</IsCustomizable><IsRenameable>1</IsRenameable><CanModifySearchSettings>1</CanModifySearchSettings><CanModifyRequirementLevelSettings>1</CanModifyRequirementLevelSettings><CanModifyAdditionalSettings>1</CanModifyAdditionalSettings>"

def write(path, text):
    p = SRC / path; p.parent.mkdir(parents=True, exist_ok=True)
    # Dataverse takes the first node of these files, so an XML header there breaks the import.
    p.write_text(("" if path.startswith(("customapis/", "environmentvariabledefinitions/")) else HEAD) + text + "\n", encoding="utf-8")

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

def flow(folder, model, support):
    """Watches one folder: hash, register, read with AI Builder, save. Any failure is shown on the Intake screen."""
    env = lambda n: f"@parameters('{ENV[n][0]} ({n})')"
    sp, dv = "shared_sharepointonline", "shared_commondataserviceforapps"
    def step(api, op, params, after=None, secret=False):
        x = {"runAfter": after or {}, "type": "OpenApiConnection", "inputs": {"host": {"apiId": f"/providers/Microsoft.PowerApps/apis/{api}", "connectionName": api, "operationId": op}, "parameters": params, "authentication": "@parameters('$authentication')"}}
        if secret: x["runtimeConfiguration"] = {"secureData": {"properties": ["inputs", "outputs"]}}  # tax data stays out of the run history
        return x
    act = lambda name, items, after=None, secret=False: step(dv, "PerformUnboundAction", {"actionName": name, **{f"item/{k}": v for k, v in items.items()}}, after, secret)
    ok = lambda n: {n: ["Succeeded"]}
    mime = "@if(endsWith(toLower(triggerBody()?['{FilenameWithExtension}']), '.pdf'), 'application/pdf', if(endsWith(toLower(triggerBody()?['{FilenameWithExtension}']), '.png'), 'image/png', 'image/jpeg'))"
    register = {"FileName": "@triggerBody()?['{FilenameWithExtension}']", "FileHash": "@outputs('Get_file_hash')?['body/Hash']", "DocumentUrl": "@triggerBody()?['{Link}']", "UploadedByEmail": "@triggerBody()?['Author']?['Email']", "IsSupportForm": support}
    read = {"recordId": env(model), "item/requestv2/mimeType": mime, "item/requestv2/base64Encoded": "@body('Get_file_content')"}
    if not support: read["item/requestv2/pages"] = "1"  # the certificate is one page, and every page costs credits
    process = {
        "Get_file_content": step(sp, "GetFileContent", {"dataset": env("ewt_ScanSite"), "id": "@triggerBody()?['{Identifier}']", "inferContentType": True}, None, True),
        "Get_file_hash": act("ewt_GetFileHash", {"Content": "@base64(body('Get_file_content'))"}, ok("Get_file_content"), True),
        "Register": act("ewt_RegisterDocument", register, ok("Get_file_hash")),
        # Two first scans of a month can compete for the first number. The one that lost tries again.
        "Register_again": act("ewt_RegisterDocument", register, {"Register": ["Failed", "TimedOut"]}),
        "Registration": {"runAfter": {"Register_again": ["Succeeded", "Skipped"]}, "type": "Compose", "inputs": "@coalesce(body('Register_again'), body('Register'))"},
        "If_not_duplicate": {"runAfter": ok("Registration"), "type": "If", "expression": {"equals": ["@outputs('Registration')?['IsDuplicate']", False]}, "else": {"actions": {}}, "actions": {
            "Read_document": step(dv, "aibuilderpredict_formsprocessing", read, None, True),
            "Reading": {"runAfter": ok("Read_document"), "type": "Compose", "inputs": {"labels": "@outputs('Read_document')?['body/responsev2/predictionOutput/labels']", "tables": "@outputs('Read_document')?['body/responsev2/predictionOutput/tables']"}, "runtimeConfiguration": {"secureData": {"properties": ["inputs"]}}},
            "Save_reading": act("ewt_SaveReading", {"IntakeFileId": "@outputs('Registration')?['IntakeFileId']", "PredictionJson": "@string(outputs('Reading'))"}, ok("Reading"), True)}},
    }
    detail = "@coalesce(" + ", ".join(f"body('{n}')?['error']?['message']" for n in ("Save_reading", "Read_document", "Register_again", "Get_file_hash")) + ", 'The file could not be processed. Open the flow run for details.')"
    actions = {
        "Process": {"runAfter": {}, "type": "Scope", "actions": process},
        "Report_failure": act("ewt_ReportFailure", {"FileName": register["FileName"], "DocumentUrl": register["DocumentUrl"], "Detail": detail, "IsSupportForm": support}, {"Process": ["Failed", "TimedOut"]}),
        "Mark_run_failed": {"runAfter": {"Report_failure": ["Succeeded", "Failed", "TimedOut"]}, "type": "Terminate", "inputs": {"runStatus": "Failed", "runError": {"message": "The file could not be processed."}}},
    }
    used = ["ewt_ScanSite", "ewt_ScanLibrary", folder, model]
    parameters = {"$connections": {"defaultValue": {}, "type": "Object"}, "$authentication": {"defaultValue": {}, "type": "SecureObject"}, **{f"{ENV[n][0]} ({n})": {"defaultValue": "", "type": "String", "metadata": {"schemaName": n, "description": ENV[n][1]}} for n in used}}
    trigger = {"recurrence": {"frequency": "Minute", "interval": 1}, "splitOn": "@triggerOutputs()?['body/value']", "type": "OpenApiConnection", "inputs": {"host": {"apiId": f"/providers/Microsoft.PowerApps/apis/{sp}", "connectionName": sp, "operationId": "GetOnNewFileItems"}, "parameters": {"dataset": env("ewt_ScanSite"), "table": env("ewt_ScanLibrary"), "folderPath": env(folder)}, "authentication": "@parameters('$authentication')"}}
    refs = {api: {"runtimeSource": "embedded", "connection": {"connectionReferenceLogicalName": name}, "api": {"name": api}} for name, (_, api) in CONNECTIONS.items()}
    return {"properties": {"connectionReferences": refs, "definition": {"$schema": "https://schema.management.azure.com/providers/Microsoft.Logic/schemas/2016-06-01/workflowdefinition.json#", "contentVersion": "1.0.0.0", "parameters": parameters, "triggers": {"When_a_file_is_added": trigger}, "actions": actions}}, "schemaVersion": "1.0.0.0"}

def write_flows():
    for name, args in FLOWS.items():
        g = gid("flow:" + name).upper(); f = f"{name.replace(' ', '')}-{g}.json"
        p = SRC / "Workflows" / f; p.parent.mkdir(parents=True, exist_ok=True); p.write_text(json.dumps(flow(*args), indent=2), encoding="utf-8")
        # Imported switched off: it needs connections, settings and a trained model first.
        write(f"Workflows/{f}.data.xml", f'<Workflow WorkflowId="{{{g.lower()}}}" Name="{name}" {XSI}><JsonFileName>/Workflows/{f}</JsonFileName><Type>1</Type><Subprocess>0</Subprocess><Category>5</Category><Mode>0</Mode><Scope>4</Scope><OnDemand>0</OnDemand><TriggerOnCreate>0</TriggerOnCreate><TriggerOnDelete>0</TriggerOnDelete><AsyncAutodelete>0</AsyncAutodelete><SyncWorkflowLogOnFailure>0</SyncWorkflowLogOnFailure><StateCode>0</StateCode><StatusCode>1</StatusCode><RunAs>1</RunAs><IsTransacted>1</IsTransacted><IntroducedVersion>1.1.0.0</IntroducedVersion><IsCustomizable>1</IsCustomizable><BusinessProcessType>0</BusinessProcessType><IsCustomProcessingStepAllowedForOtherPublishers>1</IsCustomProcessingStepAllowedForOtherPublishers><PrimaryEntity>none</PrimaryEntity><LocalizedNames><LocalizedName languagecode="1033" description="{name}" /></LocalizedNames></Workflow>')
    for n, (label, text) in ENV.items():
        lab = lambda tag, t: f'<{tag} default={quoteattr(t)}><label description={quoteattr(t)} languagecode="1033" /></{tag}>'
        write(f"environmentvariabledefinitions/{n}/environmentvariabledefinition.xml", f'<environmentvariabledefinition schemaname="{n}">{lab("description", text)}{lab("displayname", label)}<introducedversion>1.1.0.0</introducedversion><iscustomizable>1</iscustomizable><isrequired>0</isrequired><secretstore>0</secretstore><type>100000000</type></environmentvariabledefinition>')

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

def check_names():
    """Every ewt_ name and every parameter used in the C# code must exist here."""
    def calls(x):
        if isinstance(x, dict):
            if "actionName" in x: yield x["actionName"], {k[5:] for k in x if k.startswith("item/")}
            for v in x.values(): yield from calls(v)
    for name, f in FLOWS.items():
        for api, sent in calls(flow(*f)):
            if sent != set(APIS[api][2]): raise SystemExit(f"{name} sends {sorted(sent)} to {api}")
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
    write_flows()
    refs = "".join(f'<connectionreference connectionreferencelogicalname="{n}"><connectionreferencedisplayname>{l}</connectionreferencedisplayname><connectorid>/providers/Microsoft.PowerApps/apis/{a}</connectorid><iscustomizable>1</iscustomizable><promptingbehavior>0</promptingbehavior><statecode>0</statecode><statuscode>1</statuscode></connectionreference>' for n, (l, a) in CONNECTIONS.items())
    write("Other/Customizations.xml", f"<ImportExportXml {XSI}><Entities /><Roles /><Workflows /><FieldSecurityProfiles /><Templates /><EntityMaps /><EntityRelationships /><OrganizationSettings /><optionsets /><CustomControls /><SolutionPluginAssemblies /><EntityDataProviders /><connectionreferences>{refs}</connectionreferences><Languages><Language>1033</Language></Languages></ImportExportXml>")
    print(f"{len(TABLES)} tables, {len(CHOICES)} choices, {len(APIS)} actions, {len(ROLES)} roles, {len(FLOWS)} flows")

if __name__ == "__main__":
    import sys
    verify(sys.argv[2]) if sys.argv[1:2] == ["verify"] else main()
