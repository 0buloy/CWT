#!/usr/bin/env python3
"""Writes the canvas app source (canvas/src/*.pa.yaml). Run: python3 canvas/build.py

Shared parts, such as the side menu, are defined once here and repeated on each screen.
Once people edit the app in Studio, sync from there and stop using this script.
"""
import pathlib, re

SRC = pathlib.Path(__file__).resolve().parent / "src"
WIDE = "App.Width >= 1000"

# ---------- helpers ----------
def ctl(name, control, props, children=(), variant=None):
    if control in ("ModernText", "ModernButton"): props = {"AccessibleLabel": props["Text"], **props}
    return dict(name=name, control=control, props=props, children=list(children), variant=variant)

def box(name, direction, children, **p):
    d = dict(LayoutDirection=f"LayoutDirection.{direction}", LayoutAlignItems="LayoutAlignItems.Stretch", LayoutMinWidth="0", LayoutMinHeight="0", FillPortions="0", DropShadow="DropShadow.None",
             **{f"Radius{c}": "0" for c in ("TopLeft", "TopRight", "BottomLeft", "BottomRight")})
    return ctl(name, "GroupContainer", {**d, **p}, children, "AutoLayout")

def pad(x, y=None): y = x if y is None else y; return dict(PaddingLeft=str(x), PaddingRight=str(x), PaddingTop=str(y), PaddingBottom=str(y))
PANEL = dict(Fill="Color.White", BorderColor="ColorLine", BorderThickness="1", **{f"Radius{c}": "8" for c in ("TopLeft", "TopRight", "BottomLeft", "BottomRight")})

def text(name, value, width=None, size=11, height=None, color="ColorInk", weight="Normal", **p):
    d = dict(Text=value, Size=str(size), Height=str(height or round(size * 2.2)), Color=color, FontWeight=f"FontWeight.{weight}", LayoutMinWidth="0", LayoutMinHeight="0", FillPortions="0", **pad(0))
    if width: d["Width"] = str(width)
    return ctl(name, "ModernText", {**d, **p})

LOOK = dict(primary=("Primary", "Color.White"), plain=("Outline", "ColorTeal"), danger=("Outline", "ColorRed"), link=("Transparent", "ColorTeal"))
def button(name, label, on, width, look="plain", **p):
    a, c = LOOK[look]
    return ctl(name, "ModernButton", {**dict(Text=label, OnSelect=on, Width=str(width), Height="44", Size="11", FontWeight="FontWeight.Semibold", Appearance=f"ButtonAppearance.{a}", BasePaletteColor="ColorTeal" if look != "danger" else "ColorRed",
               Color=c, LayoutMinWidth="0", LayoutMinHeight="44", FillPortions="0"), **p})

def field(name, label, control, props, width=None, **p):
    """A visible label above its input."""
    d = dict(Height="44", Size="11", Appearance="Appearance.Outline", Color="ColorInk", AccessibleLabel=label, LayoutMinWidth="0", LayoutMinHeight="44", FillPortions="0", Width="Parent.Width")
    size = dict(Width=str(width)) if width else dict(FillPortions="1")
    return box("fld" + name, "Vertical", [text("lbl" + name, label, "Parent.Width", 10, 20, "ColorMute"), ctl(name, control, {**d, **props})], Height="66", LayoutGap="2", **size, **p)

html_n = lambda name, body, **p: ctl(name, "HtmlViewer", {**dict(HtmlText=body, AutoHeight="true", Size="11", Color="ColorInk", Font="Font.'Segoe UI'", LayoutMinWidth="0", LayoutMinHeight="0", FillPortions="0", Width="Parent.Width", **pad(0)), **p})

# ---------- app ----------
STAGES = [("a1", "Waiting: Tax Approver", "Tax Approver", "Approver1"), ("a2", "Waiting: Tax Sr. Manager", "Tax Sr. Manager", "Approver2"), ("a3", "Waiting: Controller", "Controller", "Approver3"),
          ("review", "Needs review", "Needs review", ""), ("arap", "With AR/AP", "With AR/AP", ""), ("rej", "Rejected", "Needs review", ""), ("done", "Completed", "Completed", ""), ("all", "All certificates", "Completed", "")]
FORMULAS = """
// Colors
ColorTeal = ColorValue("#00736d"); ColorDeep = ColorValue("#063f3d"); ColorLift = ColorValue("#0b5753"); ColorMist = ColorValue("#e4f4f2");
ColorInk = ColorValue("#12211f"); ColorMute = ColorValue("#546562"); ColorLine = ColorValue("#d3dedc"); ColorGround = ColorValue("#f3f6f5");
ColorAmber = ColorValue("#8a5200"); ColorAmberBack = ColorValue("#ffedcc"); ColorRed = ColorValue("#b3192b"); ColorRedBack = ColorValue("#fde5e7");
ColorGreen = ColorValue("#0b6b3f"); ColorGreenBack = ColorValue("#dff3e7"); ColorGray = ColorValue("#3c4c49"); ColorGrayBack = ColorValue("#e8eeed");
// Tag colors by meaning: good, warn, bad or none
TagColor(kind: Text): Color = Switch(kind, "good", ColorGreen, "warn", ColorAmber, "bad", ColorRed, ColorGray);
TagBack(kind: Text): Color = Switch(kind, "good", ColorGreenBack, "warn", ColorAmberBack, "bad", ColorRedBack, ColorGrayBack);
Money(amount: Number): Text = If(IsBlank(amount), "", Text(amount, "#,##0.00"));
// Roles decide which buttons show. Dataverse checks every action again.
HasRole(role: Text): Boolean = !IsEmpty(Filter(Split(gblAccess.Roles, ","), Value = role));
// Lists for the filters on Approvals
Queues = Table(%s);
Validations = Table({k: "any", t: "Any validation", v: [@Validation].Valid}, {k: "v", t: "Valid", v: [@Validation].Valid}, {k: "p", t: "Provisional", v: [@Validation].Provisional}, {k: "i", t: "Invalid", v: [@Validation].Invalid});
""" % ", ".join(f'{{k: "{k}", t: "{t}", s: [@Stage].\'{s}\', r: "{r}"}}' for k, t, s, r in STAGES)

APP = dict(Theme="PowerAppsTheme", StartScreen="ApprovalsScreen", Formulas=FORMULAS.strip(), OnStart="""
Set(gblAccess, Environment.ewt_GetMyAccess());
Set(gblMe, If(IsBlank(gblAccess.UserId), Blank(), GUID(gblAccess.UserId)));
Set(gblQueue, If(HasRole("Approver1"), "a1", HasRole("Approver2"), "a2", HasRole("Approver3"), "a3", HasRole("TaxUser"), "review", HasRole("ArAp"), "arap", "all"));
Set(varBusy, false);
ClearCollect(colPicked, {id: GUID(), base: 0, tax: 0}); Clear(colPicked)
""".strip())

# ---------- side menu ----------
MENU = [("Approvals", "ApprovalsScreen", "CheckmarkCircle")]
def shell(prefix, current, content, overflow="LayoutOverflow.Hide"):
    items = [ctl(f"{prefix}Menu{i}", "ModernButton", dict(Text=f'"{t}"', Icon=f'"{icon}"', AccessibleLabel=f'"{t}"', Layout=f"If({WIDE}, ButtonLayout.IconBefore, ButtonLayout.IconOnly)", Align="Align.Left",
             Appearance="ButtonAppearance.Primary", BasePaletteColor="Color.White" if t == current else "ColorDeep", Color="ColorDeep" if t == current else "Color.White", FontWeight="FontWeight.Semibold" if t == current else "FontWeight.Normal",
             Size="12", Width="Parent.Width - 24", Height="44", LayoutMinWidth="0", LayoutMinHeight="44", FillPortions="0", OnSelect=f"Navigate({screen})")) for i, (t, screen, icon) in enumerate(MENU)]
    side = box(prefix + "Side", "Vertical", [
        text(prefix + "Brand", '"EasyWT"', "Parent.Width - 24", 18, 40, "Color.White", "Bold", Visible=WIDE),
        text(prefix + "Tagline", '"Withholding tax portal"', "Parent.Width - 24", 10, 32, 'ColorValue("#b5d8d4")', Visible=WIDE), *items,
        box(prefix + "Spacer", "Vertical", [], FillPortions="1"),
        text(prefix + "Who", "User().FullName", "Parent.Width - 24", 10, 22, "Color.White", "Semibold", Visible=WIDE, Wrap="false"),
        text(prefix + "Roles", 'If(IsBlank(gblAccess.Roles), "No EasyWT role", Substitute(gblAccess.Roles, ",", ", "))', "Parent.Width - 24", 9, 54, 'ColorValue("#b5d8d4")', Visible=WIDE, VerticalAlign="VerticalAlign.Top")],
        Fill="ColorDeep", Width=f"If({WIDE}, 216, 68)", LayoutGap="4", **pad(12, 16))
    main = box(prefix + "Main", "Vertical", content, FillPortions="1", LayoutOverflowY=overflow, LayoutGap="12", **pad(24, 20))
    return box(prefix + "Root", "Horizontal", [side, main], Width="Parent.Width", Height="Parent.Height", Fill="ColorGround")

def tag(name, value, kind, width, **p):
    return text(name, value, width, 10, 26, f"TagColor({kind})", "Semibold", Fill=f"TagBack({kind})", Align="Align.Center", Wrap="false", **{f"Radius{c}": "5" for c in ("TopLeft", "TopRight", "BottomLeft", "BottomRight")}, **p)
VALID_KIND = lambda v: f"""Switch({v}, [@Validation].Valid, "good", [@Validation].Provisional, "warn", "bad")"""

def act(call, after):
    """Runs one Dataverse action once, and shows its own message if it is refused."""
    return f"Set(varBusy, true);\nIfError({call}, Notify(FirstError.Message, NotificationType.Error, 8000), {after});\nSet(varBusy, false)"

# ---------- approvals ----------
def approvals():
    find = "StartsWith('Control number', txtSearch.Text) || txtSearch.Text in 'Payor name', ddValidation.Selected.k = \"any\" || Validation = ddValidation.Selected.v"
    source = lambda extra: f"Filter(Certificates, {extra}{find})"
    waiting = source("Stage = ddQueue.Selected.s, ")
    rejected = source("Rejected = 'Rejected (Certificates)'.Yes, ")
    order = lambda s, d: f'SortByColumns({s}, "ewt_scandate", SortOrder.{d}, "ewt_name", SortOrder.{d})'
    items = f'Switch(ddQueue.Selected.k, "all", {order(source(""), "Descending")}, "done", {order(waiting, "Descending")}, "rej", {order(rejected, "Ascending")}, {order(waiting, "Ascending")})'
    count = f'Switch(ddQueue.Selected.k, "all", CountRows({source("")}), "rej", CountRows({rejected}), CountRows({waiting}))'
    mine = '(!IsBlank(ddQueue.Selected.r) && HasRole(ddQueue.Selected.r))'
    # name, heading, share of the width, value, more
    cols = [("Date", "Extracted", 11, "Text(ThisItem.'Scan date', \"dd-mmm-yyyy\")", WIDE, None), ("Payor", "Customer", 24, "ThisItem.'Payor name'", None, None), ("Base", "Tax base", 13, "Money(ThisItem.'Tax base')", None, "R"), ("Tax", "Tax withheld", 13, "Money(ThisItem.'Tax withheld')", None, "R")]
    end = [("Stage", "Stage", 16, 'Text(ThisItem.Stage) & If(ThisItem.Rejected = \'Rejected (Certificates)\'.Yes, " (rejected)")', None, None), ("Last", "Last activity", 12, "Text(ThisItem.'Last activity', \"dd-mmm-yyyy\")", WIDE, None)]
    def cell(c, head):
        n, h, share, value, shown, right = c
        extra = dict(FillPortions=str(share), Wrap="false"); 
        if shown: extra["Visible"] = shown
        if right: extra["Align"] = "Align.Right"
        return text(("hd" if head else "row") + n, f'"{h}"' if head else value, None, 10 if head else 11, 40 if head else 46, "ColorInk", "Semibold" if head else "Normal", **extra)
    header = box("aprHead", "Horizontal", [text("hdPick", f'If({mine}, "Pick", "")', 44, 10, 40, weight="Semibold"), text("hdNo", '"Control number"', 124, 10, 40, weight="Semibold"), *[cell(c, True) for c in cols], text("hdVal", '"Validation"', 104, 10, 40, weight="Semibold"), *[cell(c, False or True) for c in end]],
                 Fill="ColorMist", Height="40", LayoutGap="12", **pad(12, 0))
    pickable = f"{mine} && ThisItem.Validation = [@Validation].Valid && ThisItem.'Uploaded by'.User <> gblMe"
    row = box("rowShell", "Horizontal", [
        box("rowPickBox", "Horizontal", [ctl("rowPick", "ModernCheckbox", dict(Label='""', AccessibleLabel="\"Select \" & ThisItem.'Control number'", Default="ThisItem.Certificate in colPicked.id", Visible=pickable, Width="44", Height="44", LayoutMinWidth="0", LayoutMinHeight="44", BasePaletteColor="ColorTeal", FillPortions="0",
            OnCheck="If(ThisItem.Certificate in colPicked.id, false, CountRows(colPicked) >= 200, Notify(\"You can approve at most 200 at a time.\", NotificationType.Warning); Reset(Self), Collect(colPicked, {id: ThisItem.Certificate, base: ThisItem.'Tax base', tax: ThisItem.'Tax withheld'}))", OnUncheck="RemoveIf(colPicked, id = ThisItem.Certificate)"))], Width="44"),
        button("rowOpen", "ThisItem.'Control number'", "Set(varId, ThisItem.Certificate); Navigate(ReviewScreen)", 124, "link", Align="Align.Left", AccessibleLabel="\"Open \" & ThisItem.'Control number'", Underline="true"),
        *[cell(c, False) for c in cols], box("rowValBox", "Horizontal", [tag("rowVal", "If(ThisItem.Stage = [@Stage].Extracting, \"Reading\", Text(ThisItem.Validation))", f'If(ThisItem.Stage = [@Stage].Extracting, "none", {VALID_KIND("ThisItem.Validation")})', 100)], Width="104", LayoutAlignItems="LayoutAlignItems.Center"), *[cell(c, False) for c in end]],
        Width="Parent.TemplateWidth", Height="Parent.TemplateHeight", LayoutGap="12", LayoutAlignItems="LayoutAlignItems.Center", Fill="Color.White", BorderColor="ColorLine", BorderThickness="0", **pad(12, 0))
    pick_all = f"""ClearCollect(colPicked, ForAll(FirstN(SortByColumns(Filter(Certificates, Stage = ddQueue.Selected.s, Validation = [@Validation].Valid, 'Uploaded by'.User <> gblMe, StartsWith('Control number', txtSearch.Text) || txtSearch.Text in 'Payor name'), "ewt_scandate", SortOrder.Ascending, "ewt_name", SortOrder.Ascending), 200), {{id: Certificate, base: 'Tax base', tax: 'Tax withheld'}}))"""
    n = "CountRows(colPicked)"
    bulk = f"""If(Confirm({n} & If({n} = 1, " certificate", " certificates") & Char(10) & "Total tax base: " & Money(Sum(colPicked, base)) & Char(10) & "Total tax withheld: " & Money(Sum(colPicked, tax)) & Char(10) & Char(10) & "Provisional certificates are never included. Open those one by one.", {{Title: "Approve these certificates?", ConfirmButton: "Approve " & {n}, CancelButton: "Cancel"}}),
""" + act('Set(varResult, Environment.ewt_Approve({CertificateIds: Concat(colPicked, Text(id), ",")}))', 'Clear(colPicked); Refresh(Certificates); Notify(varResult.ApprovedCount & " approved.", NotificationType.Success)') + ")"
    any_ = f"If({n} = 0 || varBusy, DisplayMode.Disabled, DisplayMode.Edit)"
    empty = f"{count} = 0"
    return dict(name="ApprovalsScreen", props=dict(Fill="ColorGround", OnVisible="Clear(colPicked)"), children=[shell("apr", "Approvals", [
        box("aprTitleRow", "Horizontal", [text("aprTitle", '"Approvals"', None, 20, 44, weight="Bold", FillPortions="1"), button("aprRefresh", '"Refresh"', "Refresh(Certificates); Clear(colPicked)", 110)], Height="44", LayoutGap="12"),
        box("aprFilters", "Horizontal", [
            field("txtSearch", '"Control number or customer"', "ModernTextInput", dict(Type="TextInputType.Search", Placeholder='"Search"', TriggerOutput="TriggerOutput.Delayed", OnChange="Clear(colPicked)")),
            field("ddQueue", '"Queue"', "ModernDropdown", dict(Items="Queues", ItemDisplayText="ThisItem.t", Default="LookUp(Queues, k = gblQueue)", OnChange="Clear(colPicked)")),
            field("ddValidation", '"Validation"', "ModernDropdown", dict(Items="Validations", ItemDisplayText="ThisItem.t", Default="First(Validations)", OnChange="Clear(colPicked)"))], Height="66", LayoutGap="12"),
        box("aprBulk", "Horizontal", [
            button("aprPickAll", '"Select all valid"', pick_all, 160), button("aprClear", '"Clear"', "Clear(colPicked)", 90, DisplayMode=any_),
            button("aprApprove", f'If({n} = 0, "Approve selected", "Approve " & {n})', bulk, 170, "primary", DisplayMode=any_),
            text("aprPicked", f'If({n} = 0, "Select all takes the oldest 200. Yours and provisional ones are left out.", "Tax withheld: " & Money(Sum(colPicked, tax)))', None, 10, 44, "ColorMute", FillPortions="1")], Height="44", LayoutGap="10", Visible=mine),
        text("aprCount", f'{count} & " certificates, " & If(ddQueue.Selected.k in ["all", "done"], "newest first", "oldest first")', "Parent.Width", 10, 22, "ColorMute"),
        box("aprList", "Vertical", [header,
            ctl("galCertificates", "Gallery", dict(Items=items, TemplateSize="52", TemplatePadding="0", FillPortions="1", LayoutMinHeight="200", LayoutMinWidth="0", ShowScrollbar="true", TabIndex="0", AccessibleLabel='"Certificates"', DelayItemLoading="true", Visible=f"!({empty})"), [row], "Vertical"),
            text("aprEmpty", 'If(IsBlank(gblAccess.Roles), "You do not have an EasyWT role yet. Ask your Admin for access.", "Nothing here. Try another queue or clear the search.")', "Parent.Width", 11, 120, "ColorMute", Align="Align.Center", Visible=empty)],
            FillPortions="1", **PANEL)])])

# ---------- review ----------
def load(cert="varId"):
    rows = lambda t: f"Filter('{t}', Certificate.Certificate = varId)"
    return f"""Set(varCert, LookUp(Certificates, Certificate = {cert}));
ClearCollect(colChecks, SortByColumns({rows("Validation results")}, "ewt_lineno", SortOrder.Ascending));
ClearCollect(colLines, SortByColumns({rows("Income lines")}, "ewt_lineno", SortOrder.Ascending));
ClearCollect(colHistory, SortByColumns({rows("Approval history")}, "ewt_step", SortOrder.Descending));
ClearCollect(colSupport, Ungroup(ForAll({rows("Support forms")} As f, {{r: ForAll(Filter('Support lines', 'Support form'.'Support form' = f.'Support form'), {{ref: 'Reference number', day: 'Reference date', base: 'Tax base', vat: VAT, cwt: CWT}})}}), r));
ClearCollect(colEdit, ForAll(colLines, {{n: Line, nature: 'Nature of income', atc: ATC, m1: Text('1st month', "0.00", "en-US"), m2: Text('2nd month', "0.00", "en-US"), m3: Text('3rd month', "0.00", "en-US"), total: Text(Total, "0.00", "en-US"), tax: Text('Tax withheld', "0.00", "en-US")}}));
Set(varBad, "," & Concat(Filter(colChecks, Passed = 'Passed (Validation results)'.No), Check & ","))"""

# The app's own text inside HTML is fixed; everything read from a scan goes through EncodeHTML.
CELL = "border:1px solid #333;padding:4px 7px;"
def cell(label, value, check=None, style=""):
    hot = f'" & If(",{check}," in varBad, "background:#ffe39a;", "") & "' if check else ""
    return f"<td style='{CELL}{hot}{style}'><span style='color:#444;font-size:12px'>{label}</span><br>\" & {value} & \"&nbsp;</td>"
E = lambda c: f"EncodeHTML(varCert.'{c}')"
DAY = lambda c: f"Text(varCert.'{c}', \"dd-mmm-yyyy\")"
TABLE = "<table style='width:100%;border-collapse:collapse;margin-top:-1px'>"
BAR = lambda t: f"<div style='background:#d9d9d9;border:1px solid #333;margin-top:-1px;text-align:center;font-weight:700;padding:2px'>{t}</div>"
def sign(who): return f"""If(varCert.'{who} signed' = '{who} signed (Certificates)'.Yes, "Signed", "Not signed") & ": " & {E(who + " signatory name")} & ", " & {E(who + " signatory title")} & ", TIN " & {E(who + " signatory TIN")}"""

def form_html():
    line_hot = lambda *k: "\" & If(" + " || ".join(f'",{x}," in varBad' for x in k) + ", \"background:#ffe39a;\", \"\") & \""
    td = lambda v, *k, right=True: f"<td style='{CELL}{line_hot(*k) if k else ''}{'text-align:right;white-space:nowrap' if right else ''}'>\" & {v} & \"</td>"
    row = "<tr>" + td("EncodeHTML('Nature of income')", "Nature", right=False) + td("EncodeHTML(ATC)", "Atc", right=False) + "".join(td(f"Money('{m} month')", "Months") for m in ("1st", "2nd", "3rd")) + td("Money(Total)", "Total") + td("Money('Tax withheld')", "Tax") + "</tr>"
    heads = "".join(f"<th style='{CELL}text-align:left'>{h}</th>" for h in ("Income payment", "ATC", "1st month", "2nd month", "3rd month", "Total", "Tax withheld"))
    s = "<div style='background:#fff;padding:16px;font-size:13px;line-height:1.35'><b>Certificate of Creditable Tax Withheld at Source</b><br>As read from the scan. Marked fields failed a check."
    s += f"<div style='height:10px'></div>{TABLE}<tr>" + cell("1 For the period", DAY("Period from") + ' & " to " & ' + DAY("Period to"), "Period") + "</tr></table>"
    for n, who in ((2, "Payee"), (6, "Payor")):
        k = who; s += BAR(f"Part {'I' if n == 2 else 'II'}: {who}") + f"{TABLE}<tr>" + cell(f"{n} TIN", E(who + " TIN"), k + "Tin", "width:40%") + cell(f"{n + 1} Name", E(who + " name"), k + "Name") + "</tr></table>"
        s += f"{TABLE}<tr>" + cell(f"{n + 2} Registered address", E(who + " address"), k + "Address", "width:75%") + cell(f"{n + 2}A ZIP", E(who + " ZIP code"), k + "Zip") + "</tr></table>"
    s += BAR("Part III: Income payments and tax withheld") + f"{TABLE}<tr>{heads}</tr>\" & Concat(colLines, \"{row}\") & \"</table>"
    s += f"{TABLE}<tr>" + cell("Payor signatory", sign("Payor"), "PayorSignatory") + "</tr><tr>" + cell("Payee signatory", sign("Payee"), "PayeeSignatory") + "</tr></table></div>"
    return '"' + s + '"'

def support_html():
    td = lambda v, r=True: f"<td style='{CELL}{'text-align:right;white-space:nowrap' if r else ''}'>\" & {v} & \"</td>"
    row = "<tr>" + td("EncodeHTML(ref)", False) + td("Text(day, \"dd-mmm-yyyy\")", False) + td("Money(base)") + td("Money(vat)") + td("Money(cwt)") + "</tr>"
    heads = "".join(f"<th style='{CELL}text-align:left'>{h}</th>" for h in ("Reference number", "Date", "Tax base", "VAT", "CWT"))
    total = f"<tr><th colspan='2' style='{CELL}text-align:left'>Total</th>" + td("Money(Sum(colSupport, base))") + td("Money(Sum(colSupport, vat))") + td("Money(Sum(colSupport, cwt))") + "</tr>"
    return f"If(IsEmpty(colSupport), \"<div style='background:#fff;padding:24px'>No support form is paired with this certificate yet.</div>\", \"<div style='background:#fff;padding:16px;font-size:13px'><b>CWT support form</b><div style='height:10px'></div>{TABLE}<tr>{heads}</tr>\" & Concat(colSupport, \"{row}\") & \"{total}</table></div>\")"

PILL = "display:inline-block;border-radius:5px;padding:1px 8px;font-size:12px;font-weight:600;"
CHECKS = f"""Concat(SortByColumns(colChecks, "ewt_passed", SortOrder.Ascending, "ewt_lineno", SortOrder.Ascending), "<table style='width:100%;border-top:1px solid #d3dedc;font-size:14px'><tr><td style='width:66px;padding:7px 0;vertical-align:top'><span style='{PILL}" & If(Passed = 'Passed (Validation results)'.Yes, "background:#dff3e7;color:#0b6b3f'>Pass", 'Result if failed' = [@Validation].Invalid, "background:#fde5e7;color:#b3192b'>Invalid", "background:#ffedcc;color:#8a5200'>Check") & "</span></td><td style='padding:7px 0'>" & EncodeHTML(Message) & "</td></tr></table>")"""
HISTORY = """If(IsEmpty(colHistory), "No steps yet.", Concat(colHistory, "<div style='border-top:1px solid #d3dedc;padding:8px 0;font-size:14px'>" & Text(Action) & If(!IsBlank('From stage') && Action in [[@Action].Approved, [@Action].Rejected], " as " & Text('From stage')) & "<br><span style='color:#546562;font-size:13px'>" & EncodeHTML('Done by'.'Full Name') & ", " & Text('Done on', "dd-mmm-yyyy hh:mm") & If(IsBlank(Reason), "", "<br>Reason: " & EncodeHTML(Reason)) & "</span></div>"))"""
FACT = lambda k, v: f"<tr><td style='color:#546562;padding:4px 0'>{k}</td><td style='text-align:right'>\" & {v} & \"</td></tr>"
FACTS = "\"<table style='width:100%;font-size:14px'>" + FACT("Stage", "Text(varCert.Stage) & If(varCert.Rejected = 'Rejected (Certificates)'.Yes, \" (rejected)\")") + FACT("Tax base", "Money(varCert.'Tax base')") + FACT("Tax withheld", "Money(varCert.'Tax withheld')") + FACT("SAWT quarter", "If(IsBlank(varCert.'SAWT quarter'), \"Not set\", \"Q\" & varCert.'SAWT quarter' & \" \" & varCert.'SAWT year')") + FACT("Scanned", DAY("Scan date")) + FACT("Uploaded by", "EncodeHTML(varCert.'Uploaded by'.'Full Name')") + FACT("Reading confidence", "Text(varCert.'Reading confidence', \"0%\") & If(varCert.'Low reading confidence' = 'Low reading confidence (Certificates)'.Yes, \" (low)\")") + "</table>\""

EDIT = [("PayeeTin", "Payee TIN", "payeeTin", 30), ("PayeeName", "Payee name", "payeeName", 200), ("PayeeAddress", "Payee address", "payeeAddress", 500), ("PayeeZip", "Payee ZIP code", "payeeZip", 10),
        ("PayorTin", "Payor TIN", "payorTin", 30), ("PayorName", "Payor name", "payorName", 200), ("PayorAddress", "Payor address", "payorAddress", 500), ("PayorZip", "Payor ZIP code", "payorZip", 10)]
SIGNS = [(w, s, f"{w} signatory {s}") for w in ("Payor", "Payee") for s in ("name", "title", "TIN")]
LINE = [("nature", "Nature of income"), ("atc", "ATC"), ("m1", "1st month"), ("m2", "2nd month"), ("m3", "3rd month"), ("total", "Total"), ("tax", "Tax withheld")]

def review():
    is_ = lambda s: f"varCert.Stage = [@Stage].'{s}'"
    decide = "(" + " || ".join(f'({is_(s)} && HasRole("{r}"))' for _, _, s, r in STAGES[:3]) + ") && varCert.'Uploaded by'.User <> gblMe"
    fix, chase = f'({is_("Needs review")} && HasRole("TaxUser"))', f'({is_("With AR/AP")} && HasRole("ArAp"))'
    prov = "varCert.Validation = [@Validation].Provisional"
    why = "Trim(txtReason.Text)"
    done = lambda msg: f'Refresh(Certificates); Notify(varCert.\'Control number\' & "{msg}", NotificationType.Success); Reset(txtReason); Navigate(ApprovalsScreen)'
    send = lambda api, msg: act(f'Environment.{api}({{CertificateId: Text(varId), Reason: {why}}})', done(msg))
    amount = lambda c: f'Value(Substitute({c}, ",", ""), "en-US")'
    num = lambda c: f'If(IsBlank(Trim({c})), Blank(), {amount(c)})'
    date = lambda d: f'Text({d}.SelectedDate, "yyyy-mm-dd")'
    signer = lambda w: f'{{signed: chk{w}Signed.Checked, name: txt{w}Signname.Text, title: txt{w}Signtitle.Text, tin: txt{w}Signtin.Text}}'
    payload = "JSON({periodFrom: %s, periodTo: %s, %s, payorSignatory: %s, payeeSignatory: %s, lines: ForAll(colEdit, {nature: nature, atc: atc, %s})}, JSONFormat.Compact)" % (date("dpFrom"), date("dpTo"), ", ".join(f"{j}: Trim(txt{n}.Text)" for n, _, j, _ in EDIT), signer("Payor"), signer("Payee"), ", ".join(f"{j}: {num(c)}" for j, c in (("month1", "m1"), ("month2", "m2"), ("month3", "m3"), ("total", "total"), ("taxWithheld", "tax"))))
    bad_number = "!IsEmpty(Filter(colEdit, IsBlank(Trim(total)) || IsBlank(Trim(tax)) || " + " || ".join(f'IsError({num(c)})' for c in ("m1", "m2", "m3", "total", "tax")) + "))"
    resets = "; ".join([f"Reset(txt{n})" for n, *_ in EDIT] + [f"Reset(txt{w}Sign{s.lower()})" for w, s, _ in SIGNS] + ["Reset(chkPayorSigned)", "Reset(chkPayeeSigned)", "Reset(dpFrom)", "Reset(dpTo)"])
    save = lambda submit: f'If({bad_number}, Notify("Every line needs a total and tax withheld, and amounts must be numbers such as 1234.50.", NotificationType.Error),\n' + act(f'Set(varResult, Environment.ewt_SaveCorrection({{CertificateId: Text(varId), DataJson: {payload}, Submit: {submit}}}))',
        f'Refresh(Certificates);\nIf(varResult.Stage = "TaxApprover", Notify(varCert.\'Control number\' & " was sent to the Tax Approver as " & Lower(varResult.Validation) & ".", NotificationType.Success); Navigate(ApprovalsScreen),\n{load()};\nNotify({"" if submit == "false" else chr(34) + "Not submitted. " + chr(34) + " & "}"Saved as " & Lower(varResult.Validation) & "." & If(varResult.Validation = "Invalid", " See the checks marked Invalid."), If(varResult.Validation = "Invalid", NotificationType.Warning, NotificationType.Success)))') + ")"
    approve = f"""If(Confirm(varCert.'Payor name' & Char(10) & "Tax withheld: " & Money(varCert.'Tax withheld'), {{Title: "Approve " & varCert.'Control number' & "?", ConfirmButton: "Approve", CancelButton: "Cancel"}}),
""" + act(f"Environment.ewt_Approve({{CertificateIds: Text(varId), Reason: {why}}})", done(" approved.")) + ")"
    need = f"If(varBusy || IsBlank({why}), DisplayMode.Disabled, DisplayMode.Edit)"
    free = "If(varBusy, DisplayMode.Disabled, DisplayMode.Edit)"
    tabs = f'Filter([{{t: "2307 certificate", show: true}}, {{t: "Support form", show: true}}, {{t: "Correct data", show: {fix}}}, {{t: "Customer message", show: {chase}}}], show)'
    tab = lambda t: f'tabDoc.Selected.t = "{t}"'
    msg = """"Hello," & Char(10) & Char(10) & "We are processing your BIR Form 2307 for " & Text(varCert.'Period from', "dd-mmm-yyyy") & " to " & Text(varCert.'Period to', "dd-mmm-yyyy") & " (our reference " & varCert.'Control number' & ")." & Char(10) & Char(10) & If(varBad = ",", "Could you please confirm the details on the certificate?", "Could you please check the following and send a corrected copy?" & Char(10) & Concat(Filter(colChecks, Passed = 'Passed (Validation results)'.No), "- " & Message, Char(10))) & Char(10) & Char(10) & "Thank you.\""""
    inp = lambda n, label, default, mx, w: field("txt" + n, f'"{label}"', "ModernTextInput", dict(Default=default, MaxLength=str(mx), Placeholder='""'), w)
    pair = lambda name, a, b: box(name, "Horizontal", [a, b], LayoutGap="10", Height="66")
    edit = [pair("edPeriod", *[field(f"dp{x}", f'"Period {x.lower()}"', "ModernDatePicker", dict(DefaultDate=f"varCert.'Period {x.lower()}'", Format="DatePickerFormat.Short", Placeholder='"Choose a date"')) for x in ("From", "To")])]
    for i in range(0, 8, 2): edit.append(pair(f"edPair{i}", *[inp(n, l, f"varCert.'{l}'", m, None) for n, l, _, m in EDIT[i:i + 2]]))
    for w in ("Payor", "Payee"):
        edit.append(ctl(f"chk{w}Signed", "ModernCheckbox", dict(Label=f'"{w} signed"', AccessibleLabel=f'"{w} signed"', Default=f"varCert.'{w} signed' = '{w} signed (Certificates)'.Yes", Size="11", Height="44", Width="220", LayoutMinWidth="0", LayoutMinHeight="44", FillPortions="0", BasePaletteColor="ColorTeal", Color="ColorInk")))
        edit.append(box(f"edSign{w}", "Horizontal", [inp(f"{w}Sign{s.lower()}", l, f"varCert.'{l}'", 30 if s == "TIN" else 200, None) for w2, s, l in SIGNS if w2 == w], LayoutGap="10", Height="66"))
    line_in = lambda k, l: field("ln" + k, f'"{l}"', "ModernTextInput", dict(Default=f"ThisItem.{k}", TriggerOutput="TriggerOutput.FocusOut", Placeholder='""', AccessibleLabel=f'"{l}, line " & ThisItem.n', OnChange=f"Patch(colEdit, LookUp(colEdit, n = ThisItem.n), {{{k}: Self.Text}})", **({"Align": "Align.Right"} if k not in ("nature", "atc") else {})))
    lines = ctl("galLines", "Gallery", dict(Items='SortByColumns(colEdit, "n", SortOrder.Ascending)', TemplateSize="212", TemplatePadding="4", Height="436", FillPortions="0", LayoutMinHeight="436", LayoutMinWidth="0", ShowScrollbar="true", TabIndex="0", AccessibleLabel='"Income lines"'), [
        box("lnShell", "Vertical", [box("lnTop", "Horizontal", [line_in(*LINE[0]), line_in(*LINE[1])], LayoutGap="8", Height="66"), box("lnMid", "Horizontal", [line_in(*x) for x in LINE[2:5]], LayoutGap="8", Height="66"),
            box("lnEnd", "Horizontal", [*[line_in(*x) for x in LINE[5:]], button("lnRemove", '"Remove"', "RemoveIf(colEdit, n = ThisItem.n)", 100, "danger", AccessibleLabel='"Remove line " & ThisItem.n', AlignInContainer="AlignInContainer.End")], LayoutGap="8", Height="66")],
            Width="Parent.TemplateWidth", Height="Parent.TemplateHeight", LayoutGap="2", BorderColor="ColorLine", BorderThickness="1", **pad(8, 4))], "Vertical")
    edit += [text("edLinesTitle", '"Income lines"', "Parent.Width", 12, 30, weight="Semibold"), lines,
             button("edAdd", '"Add a line"', 'Collect(colEdit, {n: Coalesce(Max(colEdit, n), 0) + 1, nature: "", atc: "", m1: "", m2: "", m3: "", total: "", tax: ""})', 130)]
    paper = lambda name, t, kids, **p: box(name, "Vertical", kids, Visible=tab(t), LayoutGap="8", FillPortions="1", LayoutOverflowY="LayoutOverflow.Scroll", **{**pad(12), **p})
    left = box("rvLeft", "Vertical", [
        ctl("tabDoc", "ModernTabList", dict(Items=tabs, ItemDisplayText="ThisItem.t", Size="11", Height="44", Width="Parent.Width", LayoutMinWidth="0", LayoutMinHeight="44", FillPortions="0", BasePaletteColor="ColorTeal", AccessibleLabel='"Views of this certificate"')),
        paper("rvForm", "2307 certificate", [html_n("htmForm", form_html())], Fill='ColorValue("#7d8a88")'), paper("rvSupport", "Support form", [html_n("htmSupport", support_html())], Fill='ColorValue("#7d8a88")'),
        paper("rvEdit", "Correct data", edit), paper("rvMessage", "Customer message", [text("msgNote", '"Edit this before you send it. EasyWT does not send it for you."', "Parent.Width", 10, 24, "ColorMute"),
            ctl("txtMessage", "ModernTextInput", dict(Type="TextInputType.Multiline", Default=msg, AccessibleLabel='"Message to the customer"', Size="11", Height="320", Width="Parent.Width", LayoutMinWidth="0", LayoutMinHeight="320", FillPortions="0", Appearance="Appearance.Outline", Color="ColorInk")),
            button("msgCopy", '"Copy text"', 'Copy(txtMessage.Text); Notify("Copied.", NotificationType.Success)', 130)])], **PANEL, **{"FillPortions": f"If({WIDE}, 14, 0)", "Height": "620"})
    section = lambda name, title, body: box(name, "Vertical", [text(name + "Title", title, "Parent.Width", 12, 28, weight="Semibold"), html_n(name + "Html", body)], Height=f"{name}Html.Height + 60", LayoutGap="4", **PANEL, **pad(14, 12))
    failed = "CountRows(Filter(colChecks, Passed = 'Passed (Validation results)'.No))"
    right = box("rvRight", "Vertical", [section("rvChecks", f'If(IsEmpty(colChecks), "Not checked yet", {failed} = 0, "All " & CountRows(colChecks) & " checks passed", {failed} & " of " & CountRows(colChecks) & " checks need attention")', CHECKS),
        section("rvFacts", '"Summary"', FACTS), section("rvHistory", '"History"', HISTORY)], LayoutGap="12", LayoutOverflowY="LayoutOverflow.Scroll", FillPortions=f"If({WIDE}, 10, 0)", Height="620")
    can = f"({decide}) || {fix} || {chase}"
    note = f"""If({is_("Completed")}, "Completed. No further action.", varCert.'Uploaded by'.User = gblMe && Text(varCert.Stage) in ["Tax Approver", "Tax Sr. Manager", "Controller"], "Waiting for the " & Text(varCert.Stage) & ". You uploaded this one, so someone else must approve it.", {is_("With AR/AP")}, "With AR/AP, who are asking the customer.", {is_("Needs review")}, "Waiting for a Tax User to review it.", {is_("Extracting")}, "Still being read.", "Waiting for the " & Text(varCert.Stage) & ".")"""
    label = f'If({decide}, If({prov}, "Reason (needed: this certificate is provisional)", "Reason (needed to reject)"), {chase}, "What did the customer confirm or send?", "Reason (needed to return it to AR/AP)")'
    bar = box("rvActions", "Horizontal", [text("rvNote", note, None, 11, 66, "ColorMute", FillPortions="1", Visible=f"!({can})"),
        field("txtReason", label, "ModernTextInput", dict(Placeholder='"Type a reason"', MaxLength="2000"), None, Visible=can),
        button("btnReject", '"Reject"', send("ewt_Reject", " rejected and returned."), 110, "danger", DisplayMode=need, Visible=decide),
        button("btnApprove", '"Approve"', approve, 120, "primary", DisplayMode=f"If(varBusy || ({prov} && IsBlank({why})), DisplayMode.Disabled, DisplayMode.Edit)", Visible=decide),
        button("btnToArAp", '"Return to AR/AP"', send("ewt_ReturnToArAp", " returned to AR/AP."), 150, "danger", DisplayMode=need, Visible=fix),
        button("btnSave", '"Save"', save("false"), 90, DisplayMode=free, Visible=fix), button("btnSubmit", '"Save and submit"', save("true"), 160, "primary", DisplayMode=free, Visible=fix),
        button("btnToTax", '"Send to Tax User"', send("ewt_SendToTaxUser", " sent to the Tax User."), 170, "primary", DisplayMode=need, Visible=chase)],
        Height="90", LayoutGap="10", LayoutAlignItems="LayoutAlignItems.End", **PANEL, **pad(14, 12))
    title = box("rvTitleRow", "Horizontal", [button("rvBack", '"Back to list"', "Navigate(ApprovalsScreen)", 130), text("rvTitle", "varCert.'Control number'", 150, 18, 44, weight="Bold", Wrap="false"), tag("rvTag", "Text(varCert.Validation)", VALID_KIND("varCert.Validation"), 100),
        text("rvPayor", "varCert.'Payor name'", None, 12, 44, FillPortions="1", Wrap="false"), button("rvScan", '"Open scan"', "Launch(varCert.'Document link')", 130, Visible="StartsWith(varCert.'Document link', \"https://\")")], Height="44", LayoutGap="12", LayoutAlignItems="LayoutAlignItems.Center")
    # Side by side on a wide screen; stacked and scrolling on a narrow one.
    body = box("rvBody", "Horizontal", [left, right], LayoutDirection=f"If({WIDE}, LayoutDirection.Horizontal, LayoutDirection.Vertical)", LayoutGap="12", FillPortions="1", LayoutOverflowY=f"If({WIDE}, LayoutOverflow.Hide, LayoutOverflow.Scroll)")
    return dict(name="ReviewScreen", props=dict(Fill="ColorGround", OnVisible=load() + f";\n{resets}; Reset(txtReason); Reset(txtMessage); Reset(tabDoc)"), children=[shell("rv", "Approvals", [title, body, bar])])

# ---------- output ----------
def emit(c, depth):
    i = "  " * depth; out = [f"{i}- {c['name']}:", f"{i}    Control: {c['control']}"]
    if c["variant"]: out.append(f"{i}    Variant: {c['variant']}")
    out += [f"{i}    Properties:"] + props(c["props"], depth + 3)
    if c["children"]: out.append(f"{i}    Children:"); [out.extend(emit(k, depth + 3)) for k in c["children"]]
    return out
def props(p, depth):
    i = "  " * depth; out = []
    for k, v in p.items():
        lines = v.split("\n"); out += [f"{i}{k}: |-", f"{i}  ={lines[0]}"] + [f"{i}  {l}" for l in lines[1:]]
    return out

def main():
    SRC.mkdir(exist_ok=True)
    for old in SRC.glob("*.pa.yaml"): old.unlink()
    screens = [approvals(), review()]; seen = []
    for s in screens:
        out = ["Screens:", f"  {s['name']}:", "    Properties:", *props(s["props"], 3), "    Children:"]
        for c in s["children"]: out += emit(c, 3)
        (SRC / f"{s['name']}.pa.yaml").write_text("\n".join(out) + "\n", encoding="utf-8")
        seen += re.findall(r"^\s*- (\w+):$", "\n".join(out), re.M)
    twice = {n for n in seen if seen.count(n) > 1}
    if twice: raise SystemExit(f"Control names used twice: {sorted(twice)}")
    (SRC / "App.pa.yaml").write_text("\n".join(["App:", "  Properties:", *props(APP, 2)]) + "\n", encoding="utf-8")
    (SRC / "_EditorState.pa.yaml").write_text("EditorState:\n  ScreensOrder:\n" + "".join(f"    - {s['name']}\n" for s in screens), encoding="utf-8")
    print(f"{len(screens)} screens, {len(seen)} controls")
main()
