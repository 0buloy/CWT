#!/usr/bin/env python3
"""Writes the canvas app source (canvas/src/*.pa.yaml). Run: python3 canvas/build.py

Shared parts, such as the side menu, are defined once here and repeated on each screen.
Once people edit the app in Studio, sync from there and stop using this script.
"""
import pathlib, re

SRC = pathlib.Path(__file__).resolve().parent / "src"
WIDE = "App.Width >= 1000"
# The flows, under the names they have in the app.
READ_FLOW = "EasyWTReadfile"
SAVE_FLOW, SCAN_FLOW = "EasyWTSavefile", "EasyWTGetscan"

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
WAITS = dict(a1="TaxApprover", a2="TaxSeniorManager", a3="Controller", review="NeedsReview", arap="WithArAp")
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
// The sentence inside a Dataverse error, without the technical text around it
Plain(raw: Text): Text = IfError(Coalesce(Text(ParseJSON(Mid(raw, Find("{", raw))).error.message), raw), raw);
// Set this to true once the two intake flows are on, so uploaded scans are read.
ReadingOn = true;
Years = ForAll(Sequence(5, 0) As n, {Value: Text(Year(Today()) - n.Value, "0")});
// Certificates waiting for any of my roles, shown in the menu
MyWaiting = If(HasRole("Approver1"), CountRows(Filter(Certificates, Stage = [@Stage].'Tax Approver')), 0) + If(HasRole("Approver2"), CountRows(Filter(Certificates, Stage = [@Stage].'Tax Sr. Manager')), 0) + If(HasRole("Approver3"), CountRows(Filter(Certificates, Stage = [@Stage].Controller)), 0) + If(HasRole("TaxUser"), CountRows(Filter(Certificates, Stage = [@Stage].'Needs review')), 0) + If(HasRole("ArAp"), CountRows(Filter(Certificates, Stage = [@Stage].'With AR/AP')), 0);
IntakeFilters = Table(%INTAKE%);
ResultFilters = Table(%RESULT%);
ReportColumns = Table(%COLUMNS%);
DateColumns = Filter(ReportColumns, d);
// Lists for the filters on Approvals
Queues = Table(%s);
Validations = Table({k: "any", t: "Any validation", v: [@Validation].Valid}, {k: "v", t: "Valid", v: [@Validation].Valid}, {k: "p", t: "Provisional", v: [@Validation].Provisional}, {k: "i", t: "Invalid", v: [@Validation].Invalid});
""".replace("%INTAKE%", ", ".join(['{t: "Any status", any: true, v: [@\'Intake status\'].Ready}'] + [f'{{t: "{x}", any: false, v: [@\'Intake status\'].{x}}}' for x in ("Extracting", "Ready", "Failed", "Duplicate", "Unpaired")]))
FORMULAS = FORMULAS.replace("%RESULT%", ", ".join(['{t: "Any result", any: true, v: [@\'Recon result\'].Matched}'] + [f'{{t: "{x}", any: false, v: [@\'Recon result\'].\'{x}\'}}' for x in ("Matched", "Amount difference", "Pending 2307", "Missing reference", "Reversed", "Not in Oracle")]))
COLUMNS = [("controlNumber", "Control number", 0), ("payorName", "Payor's registered name", 0), ("payorTin", "Payor TIN", 0), ("nature", "Nature of income", 0), ("atc", "ATC code", 0), ("rate", "Tax rate", 0), ("taxBase", "Tax base", 0), ("taxWithheld", "Tax withheld", 0),
           ("validation", "Validation", 0), ("status", "Status", 0), ("extractDate", "Extract date", 1), ("periodTo", "Period to date", 1), ("a1Date", "A1 date", 1), ("a2Date", "A2 date", 1), ("a3Date", "A3 date", 1), ("completedDate", "Completed date", 1), ("rejectedDate", "Rejected date", 1)]
FORMULAS = FORMULAS.replace("%COLUMNS%", ", ".join(f'{{k: "{k}", t: "{t}", d: {"true" if d else "false"}}}' for k, t, d in COLUMNS))
FORMULAS = FORMULAS % ", ".join(f'{{k: "{k}", t: "{t}", s: [@Stage].\'{s}\', r: "{r}", j: "{WAITS.get(k, '')}"}}' for k, t, s, r in STAGES)

APP = dict(Theme="PowerAppsTheme", StartScreen="DashboardScreen", Formulas=FORMULAS.strip(), OnStart="""
Set(gblAccess, Environment.ewt_GetMyAccess());
Set(gblMe, If(IsBlank(gblAccess.UserId), Blank(), GUID(gblAccess.UserId)));
Set(gblQueue, If(HasRole("Approver1"), "a1", HasRole("Approver2"), "a2", HasRole("Approver3"), "a3", HasRole("TaxUser"), "review", HasRole("ArAp"), "arap", "all"));
Set(varBusy, false); Set(gblJump, false); Set(varYear, Text(Year(Today()), "0"));
ClearCollect(colPicked, {id: GUID(), base: 0, tax: 0}); Clear(colPicked)
""".strip())

# ---------- side menu ----------
MENU = [("Dashboard", "DashboardScreen", "Home"), ("Intake", "IntakeScreen", "DocumentAdd"), ("Approvals", "ApprovalsScreen", "CheckmarkCircle"), ("Recon", "ReconScreen", "ArrowSwap"),
        ("Reports", "ReportsScreen", "DocumentText"), ("Users", "UsersScreen", "People"), ("Ask AI", "AskScreen", "Chat")]
def shell(prefix, current, content, overflow="LayoutOverflow.Hide"):
    # Studio mixes up the order when controls move, so a changed menu needs new control names here.
    side_ = prefix + ("Bar" if prefix in ("apr", "rv") else "")
    # The current page is a white box behind a see-through button. A white button palette turns gray.
    items = [box(f"{side_}Page{i}", "Horizontal", [ctl(f"{side_}Nav{i}", "ModernButton", dict(Text='"Approvals" & If(MyWaiting > 0, " (" & MyWaiting & ")")' if t == "Approvals" else f'"{t}"', Icon=f'"{icon}"', AccessibleLabel=f'"{t}"', Layout=f"If({WIDE}, ButtonLayout.IconBefore, ButtonLayout.IconOnly)", Align="Align.Left",
             Appearance="ButtonAppearance.Transparent", BasePaletteColor="ColorTeal", Color="ColorDeep" if t == current else "Color.White", FontWeight="FontWeight.Semibold" if t == current else "FontWeight.Normal",
             Size="12", Width="Parent.Width", Height="44", LayoutMinWidth="0", LayoutMinHeight="44", FillPortions="0", OnSelect=f"Navigate({screen})"))],
             Width="Parent.Width - 24", Height="44", Fill="Color.White" if t == current else "ColorDeep", **{f"Radius{c}": "7" for c in ("TopLeft", "TopRight", "BottomLeft", "BottomRight")}) for i, (t, screen, icon) in enumerate(MENU)]
    side = box(side_ + "Side", "Vertical", [
        text(side_ + "Brand", '"EasyWT"', "Parent.Width - 24", 18, 40, "Color.White", "Bold", Visible=WIDE),
        text(side_ + "Tagline", '"Withholding tax portal"', "Parent.Width - 24", 10, 32, 'ColorValue("#b5d8d4")', Visible=WIDE), *items,
        box(side_ + "Spacer", "Vertical", [], FillPortions="1"),
        text(side_ + "Who", "User().FullName", "Parent.Width - 24", 10, 22, "Color.White", "Semibold", Visible=WIDE, Wrap="false"),
        text(side_ + "Roles", 'If(IsBlank(gblAccess.Roles), "No EasyWT role", Substitute(gblAccess.Roles, ",", ", "))', "Parent.Width - 24", 9, 54, 'ColorValue("#b5d8d4")', Visible=WIDE, VerticalAlign="VerticalAlign.Top")],
        Fill="ColorDeep", Width=f"If({WIDE}, 216, 68)", LayoutGap="4", **pad(12, 16))
    main = box(prefix + "Main", "Vertical", content, FillPortions="1", LayoutOverflowY=overflow, LayoutGap="12", **pad(24, 20))
    return box(prefix + "Root", "Horizontal", [side, main], Width="Parent.Width", Height="Parent.Height", Fill="ColorGround")

def tag(name, value, kind, width, **p):
    return text(name, value, width, 10, 26, f"TagColor({kind})", "Semibold", Fill=f"TagBack({kind})", Align="Align.Center", Wrap="false", **{f"Radius{c}": "5" for c in ("TopLeft", "TopRight", "BottomLeft", "BottomRight")}, **p)
VALID_KIND = lambda v: f"""Switch({v}, [@Validation].Valid, "good", [@Validation].Provisional, "warn", "bad")"""

def act(call, after):
    """Runs one or more calls, stops at the first that fails and shows its message. The rest runs only if all worked."""
    # Set keeps an error in the variable and carries on, so the variable is checked as well.
    calls = [re.sub(r"^Set\((\w+),.*\)$", lambda m: f"{m[0]}; IsBlank({m[1]})", c, flags=re.S) for c in ([call] if isinstance(call, str) else call)]
    steps = ",\n".join(f"{c}, Notify(Plain(FirstError.Message), NotificationType.Error, 8000)" for c in calls)
    return f"Set(varBusy, true);\nIfError({steps}, {after});\nSet(varBusy, false)"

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
    cols = [("Date", "Extracted", 88, "Text(ThisItem.'Scan date', \"dd-mmm-yyyy\")", WIDE, None), ("Payor", "Customer", 24, "ThisItem.'Payor name'", None, None), ("Base", "Tax base", 13, "Money(ThisItem.'Tax base')", None, "R"), ("Tax", "Tax withheld", 13, "Money(ThisItem.'Tax withheld')", None, "R")]
    end = [("Stage", "Stage", 16, 'Text(ThisItem.Stage) & If(ThisItem.Rejected = \'Rejected (Certificates)\'.Yes, " (rejected)")', None, None), ("Last", "Last activity", 88, "Text(ThisItem.'Last activity', \"dd-mmm-yyyy\")", WIDE, None)]
    def cell(c, head):
        n, h, share, value, shown, right = c
        extra = dict(Wrap="false", **(dict(Width=str(share)) if share >= 60 else dict(FillPortions=str(share))))
        if shown: extra["Visible"] = shown
        if right: extra["Align"] = "Align.Right"
        return text(("hd" if head else "row") + n, f'"{h}"' if head else value, None, 10 if head else 11, 40 if head else 46, "ColorInk", "Semibold" if head else "Normal", **extra)
    header = box("aprHead", "Horizontal", [text("hdPick", f'If({mine}, "Pick", "")', 44, 10, 40, weight="Semibold"), text("hdNo", '"Control number"', 124, 10, 40, weight="Semibold"), *[cell(c, True) for c in cols], text("hdVal", '"Validation"', 104, 10, 40, weight="Semibold"), *[cell(c, False or True) for c in end]],
                 Fill="ColorMist", Height="40", LayoutGap="12", **{**pad(12, 0), "PaddingRight": "24"})
    pickable = f"{mine} && ThisItem.Validation = [@Validation].Valid && ThisItem.'Uploaded by'.User <> gblMe"
    row = box("rowShell", "Horizontal", [
        box("rowPickBox", "Horizontal", [ctl("rowPick", "ModernCheckbox", dict(Label='""', AccessibleLabel="\"Select \" & ThisItem.'Control number'", Default="ThisItem.Certificate in colPicked.id", Visible=pickable, Width="44", Height="44", LayoutMinWidth="0", LayoutMinHeight="44", BasePaletteColor="ColorTeal", FillPortions="0",
            OnCheck="If(ThisItem.Certificate in colPicked.id, false, CountRows(colPicked) >= 200, Notify(\"You can approve at most 200 at a time.\", NotificationType.Warning); Reset(Self), Collect(colPicked, {id: ThisItem.Certificate, base: ThisItem.'Tax base', tax: ThisItem.'Tax withheld'}))", OnUncheck="RemoveIf(colPicked, id = ThisItem.Certificate)"))], Width="44"),
        button("rowOpen", "ThisItem.'Control number'", "Set(varId, ThisItem.Certificate); Navigate(ReviewScreen)", 124, "link", Align="Align.Left", AccessibleLabel="\"Open \" & ThisItem.'Control number'", Underline="true"),
        *[cell(c, False) for c in cols], box("rowValBox", "Horizontal", [tag("rowVal", "If(ThisItem.Stage = [@Stage].Extracting, \"Reading\", Text(ThisItem.Validation))", f'If(ThisItem.Stage = [@Stage].Extracting, "none", {VALID_KIND("ThisItem.Validation")})', 100)], Width="104", LayoutAlignItems="LayoutAlignItems.Center"), *[cell(c, False) for c in end]],
        Width="Parent.TemplateWidth", Height="Parent.TemplateHeight", LayoutGap="12", LayoutAlignItems="LayoutAlignItems.Center", Fill="Color.White", BorderColor="ColorLine", BorderThickness="0", **{**pad(12, 0), "PaddingRight": "24"})
    pick_all = f"""ClearCollect(colPicked, ForAll(FirstN(SortByColumns(Filter(Certificates, Stage = ddQueue.Selected.s, Validation = [@Validation].Valid, 'Uploaded by'.User <> gblMe, StartsWith('Control number', txtSearch.Text) || txtSearch.Text in 'Payor name'), "ewt_scandate", SortOrder.Ascending, "ewt_name", SortOrder.Ascending), 200), {{id: Certificate, base: 'Tax base', tax: 'Tax withheld'}}))"""
    n = "CountRows(colPicked)"
    bulk = f"""If(Confirm({n} & If({n} = 1, " certificate", " certificates") & Char(10) & "Total tax base: " & Money(Sum(colPicked, base)) & Char(10) & "Total tax withheld: " & Money(Sum(colPicked, tax)) & Char(10) & Char(10) & "Provisional certificates are never included. Open those one by one.", {{Title: "Approve these certificates?", ConfirmButton: "Approve " & {n}, CancelButton: "Cancel"}}),
""" + act('Set(varResult, Environment.ewt_Approve({CertificateIds: Concat(colPicked, Text(id), ",")}))', 'Clear(colPicked); Refresh(Certificates); Notify(varResult.ApprovedCount & " approved.", NotificationType.Success)') + ")"
    any_ = f"If({n} = 0 || varBusy, DisplayMode.Disabled, DisplayMode.Edit)"
    empty = f"{count} = 0"
    return dict(name="ApprovalsScreen", props=dict(Fill="ColorGround", OnVisible="Clear(colPicked); If(gblJump, Set(gblJump, false); Reset(ddQueue); Reset(txtSearch); Reset(ddValidation))"), children=[shell("apr", "Approvals", [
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

# What the reading was unsure about on the paired support forms. Nobody approves a support form, so the reviewer must see it.
DOUBTS = "Filter('Intake files', Certificate.Certificate = varId, 'Support form' = 'Support form (Intake files)'.Yes, \"Please check:\" in Detail)"
def support_html():
    td = lambda v, r=True: f"<td style='{CELL}{'text-align:right;white-space:nowrap' if r else ''}'>\" & {v} & \"</td>"
    row = "<tr>" + td("EncodeHTML(ref)", False) + td("Text(day, \"dd-mmm-yyyy\")", False) + td("Money(base)") + td("Money(vat)") + td("Money(cwt)") + "</tr>"
    heads = "".join(f"<th style='{CELL}text-align:left'>{h}</th>" for h in ("Reference number", "Date", "Tax base", "VAT", "CWT"))
    total = f"<tr><th colspan='2' style='{CELL}text-align:left'>Total</th>" + td("Money(Sum(colSupport, base))") + td("Money(Sum(colSupport, vat))") + td("Money(Sum(colSupport, cwt))") + "</tr>"
    return f"If(IsEmpty(colSupport), \"<div style='background:#fff;padding:24px'>No support form is paired with this certificate yet.</div>\", \"<div style='background:#fff;padding:16px;font-size:13px'><b>CWT support form</b><div style='height:10px'></div>\" & Concat({DOUBTS}, \"<div style='background:#ffedcc;color:#8a5200;padding:8px 10px;margin-bottom:10px'>\" & EncodeHTML(Mid(Detail, Find(\"Please check:\", Detail))) & \"</div>\") & \"{TABLE}<tr>{heads}</tr>\" & Concat(colSupport, \"{row}\") & \"{total}</table></div>\")"

PILL = "display:inline-block;border-radius:5px;padding:1px 8px;font-size:12px;font-weight:600;"
CHECKS = f"""Concat(SortByColumns(colChecks, "ewt_passed", SortOrder.Ascending, "ewt_lineno", SortOrder.Ascending), "<table style='width:100%;border-top:1px solid #d3dedc;font-size:14px'><tr><td style='width:66px;padding:7px 0;vertical-align:top'><span style='{PILL}" & If(Passed = 'Passed (Validation results)'.Yes, "background:#dff3e7;color:#0b6b3f'>Pass", 'Result if failed' = [@Validation].Invalid, "background:#fde5e7;color:#b3192b'>Invalid", "background:#ffedcc;color:#8a5200'>Check") & "</span></td><td style='padding:7px 0'>" & EncodeHTML(Message) & "</td></tr></table>")"""
HISTORY = """If(IsEmpty(colHistory), "No steps yet.", Concat(colHistory, "<div style='border-top:1px solid #d3dedc;padding:8px 0;font-size:14px'>" & Text(Action) & If(!IsBlank('From stage') && Action in [[@Action].Approved, [@Action].Rejected], " as " & Text('From stage')) & "<br><span style='color:#546562;font-size:13px'>" & EncodeHTML('Done by'.'Full Name') & ", " & Text('Done on', "dd-mmm-yyyy hh:mm") & If(IsBlank(Reason), "", "<br>Reason: " & EncodeHTML(Reason)) & "</span></div>"))"""
FACT = lambda k, v: f"<tr><td style='color:#546562;padding:4px 0'>{k}</td><td style='text-align:right'>\" & {v} & \"</td></tr>"
FACTS = "\"<table style='width:100%;font-size:14px'>" + FACT("Stage", "Text(varCert.Stage) & If(varCert.Rejected = 'Rejected (Certificates)'.Yes, \" (rejected)\")") + FACT("Tax base", "Money(varCert.'Tax base')") + FACT("Tax withheld", "Money(varCert.'Tax withheld')") + FACT("SAWT quarter", "If(IsBlank(varCert.'SAWT quarter'), \"Not set\", \"Q\" & varCert.'SAWT quarter' & \" \" & varCert.'SAWT year')") + FACT("Support form", f"If(IsEmpty(colSupport), \"Not paired\", IsEmpty({DOUBTS}), \"Paired\", \"Please check, see its tab\")") + FACT("Scanned", DAY("Scan date")) + FACT("Uploaded by", "EncodeHTML(varCert.'Uploaded by'.'Full Name')") + FACT("Reading confidence", "Text(varCert.'Reading confidence', \"0%\") & If(varCert.'Low reading confidence' = 'Low reading confidence (Certificates)'.Yes, \" (low)\")") + "</table>\""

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
    tabs = f'Filter([{{t: "2307 certificate", show: true}}, {{t: "Scan", show: StartsWith(varCert.\'Document link\', "https://")}}, {{t: "Support form", show: true}}, {{t: "Correct data", show: {fix}}}, {{t: "Customer message", show: {chase}}}], show)'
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
    is_pdf = 'StartsWith(varScan, "data:application/pdf")'
    # The scan is fetched only when someone opens its tab, and once per certificate.
    show_scan = f"""If(Self.Selected.t = "Scan" && varScanState = "", Set(varScanState, "wait"); IfError(Set(varScan, {SCAN_FLOW}.Run(varCert.'Document link').content); IsBlank(varScan), Set(varScanState, "bad"), Set(varScanState, "ok")))"""
    paper = lambda name, t, kids, **p: box(name, "Vertical", kids, Visible=tab(t), LayoutGap="8", FillPortions="1", LayoutOverflowY="LayoutOverflow.Scroll", **{**pad(12), **p})
    left = box("rvLeft", "Vertical", [
        ctl("tabDoc", "ModernTabList", dict(Items=tabs, ItemDisplayText="ThisItem.t", Size="11", Height="44", Width="Parent.Width", LayoutMinWidth="0", LayoutMinHeight="44", FillPortions="0", BasePaletteColor="ColorTeal", AccessibleLabel='"Views of this certificate"', OnSelect=show_scan)),
        paper("rvForm", "2307 certificate", [html_n("htmForm", form_html())], Fill='ColorValue("#7d8a88")'), paper("rvSupport", "Support form", [html_n("htmSupport", support_html())], Fill='ColorValue("#7d8a88")'),
        paper("rvScanBox", "Scan", [text("rvScanNote", f'If(!({WIDE}), "The screen is too narrow to show the scan here. Use Open scan.", varScanState = "bad", "The scan could not be shown here. Use Open scan.", varScanState = "ok", "", "Opening the scan...")', "Parent.Width", 11, 44, "Color.White", Visible=f'varScanState <> "ok" || !({WIDE})'),
            ctl("imgScan", "Image", dict(Image="varScan", AccessibleLabel="\"Scan of \" & varCert.'Control number'", ImagePosition="ImagePosition.Fit", Visible=f'varScanState = "ok" && !{is_pdf}', Width="Parent.Width", FillPortions="1", LayoutMinWidth="0", LayoutMinHeight="100"))], Fill='ColorValue("#7d8a88")'),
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
    title = box("rvTitleRow", "Horizontal", [button("rvBack", '"Back"', "Back()", 90), text("rvTitle", "varCert.'Control number'", 150, 18, 44, weight="Bold", Wrap="false"), tag("rvTag", "Text(varCert.Validation)", VALID_KIND("varCert.Validation"), 100),
        text("rvPayor", "varCert.'Payor name'", None, 12, 44, FillPortions="1", Wrap="false"), button("rvScan", '"Open scan"', "Launch(varCert.'Document link')", 130, Visible="StartsWith(varCert.'Document link', \"https://\")")], Height="44", LayoutGap="12", LayoutAlignItems="LayoutAlignItems.Center")
    # Side by side on a wide screen; stacked and scrolling on a narrow one.
    body = box("rvBody", "Horizontal", [left, right], LayoutDirection=f"If({WIDE}, LayoutDirection.Horizontal, LayoutDirection.Vertical)", LayoutGap="12", FillPortions="1", LayoutOverflowY=f"If({WIDE}, LayoutOverflow.Hide, LayoutOverflow.Scroll)")
    # Studio allows a PDF viewer only directly on a screen, so it is laid over the Scan tab. The numbers follow shell() and the boxes above.
    viewer = ctl("pdfScan", "PDFViewer", dict(Document="varScan", X=f"If({WIDE}, 216, 68) + 24", Y="120", Width="rvLeft.Width", Height="Parent.Height - 242", ShowControls="true", Zoom="Zoom.FitWidth", Fill='ColorValue("#7d8a88")', Visible=f'{tab("Scan")} && {WIDE} && varScanState = "ok" && {is_pdf}'))
    return dict(name="ReviewScreen", props=dict(Fill="ColorGround", OnVisible='Set(varScan, ""); Set(varScanState, "");\n' + load() + f";\n{resets}; Reset(txtReason); Reset(txtMessage); Reset(tabDoc)"), children=[shell("rv", "Approvals", [title, body, bar]), viewer])

# ---------- tables on the other screens ----------
def table(p, items, cols, empty, size=52, **box_props):
    """A heading row over a scrolling list. A column is (name, heading, size, value or control, "R" for right, "N" to hide when narrow, "W" to wrap).
    A size below 60 is a share of the free width. A larger one is a fixed width."""
    fit = lambda n: dict(Width=str(n)) if n >= 60 else dict(FillPortions=str(n))
    def more(c): return {**({"Align": "Align.Right"} if "R" in c[4:] else {}), **({"Visible": WIDE} if "N" in c[4:] else {})}
    heads = [text(f"{p}Hd{c[0]}", f'"{c[1]}"', None, 10, 40, weight="Semibold", Wrap="false", **fit(c[2]), **more(c)) for c in cols]
    cells = [box(f"{p}Bx{c[0]}", "Horizontal", [c[3]], LayoutAlignItems="LayoutAlignItems.Center", **fit(c[2]), **{k: v for k, v in more(c).items() if k == "Visible"}) if isinstance(c[3], dict)
             else text(f"{p}Rw{c[0]}", c[3], None, 11, size - 6, Wrap="true" if "W" in c[4:] else "false", **fit(c[2]), **more(c)) for c in cols]
    none = f"IsEmpty({p}Gal.AllItems)"
    return box(p + "Table", "Vertical", [box(p + "Head", "Horizontal", heads, Fill="ColorMist", Height="40", LayoutGap="12", **{**pad(12, 0), "PaddingRight": "24"}),
        ctl(p + "Gal", "Gallery", dict(Items=items, TemplateSize=str(size), TemplatePadding="0", FillPortions="1", LayoutMinHeight="60", LayoutMinWidth="0", ShowScrollbar="true", TabIndex="0", AccessibleLabel='"List"', DelayItemLoading="true"),
            [box(p + "Shell", "Horizontal", cells, Width="Parent.TemplateWidth", Height="Parent.TemplateHeight", LayoutGap="12", LayoutAlignItems="LayoutAlignItems.Center", Fill="Color.White", **{**pad(12, 0), "PaddingRight": "24"})], "Vertical"),
        text(p + "None", empty, "Parent.Width", 11, 60, "ColorMute", Align="Align.Center", Visible=none)], **{"FillPortions": "1", **PANEL, **box_props})

def heading(p, title, *right): return box(p + "TitleRow", "Horizontal", [text(p + "Title", f'"{title}"', None, 20, 44, weight="Bold", FillPortions="1"), *right], Height="44", LayoutGap="12", LayoutAlignItems="LayoutAlignItems.Center")
def drop(name, label, items, show, default, change, width=None, **p): return field(name, label, "ModernDropdown", dict(Items=items, ItemDisplayText=show, Default=default, OnChange=change), width, **p)
def panel(name, kids, **p): return box(name, "Vertical", kids, **{"LayoutGap": "8", **PANEL, **pad(16, 14), **p})
def screen(name, prefix, current, visible, content): return dict(name=name, props=dict(Fill="ColorGround", **({"OnVisible": visible} if visible else {})), children=[shell(prefix, current, content)])
def open_button(name): return button(name, '"Open file"', 'Launch(varLink & If(EndsWith(varLink, ".xlsx"), "?web=1", ""))', 110, Visible="!IsBlank(varLink)")
def export_button(name, report, options, ready="true", width=150, look="plain", **p):
    """Dataverse builds the Excel file and a flow saves it in SharePoint. Then the Open file button shows.
    The browser blocks a tab that opens by itself, because saving takes longer than it allows after a click."""
    on = 'Set(varLink, "");\n' + act([f'Set(varExport, Environment.ewt_ExportReport({{Report: "{report}", OptionsJson: {options}}}))', f'Set(varLink, {SAVE_FLOW}.Run("export", varExport.FileName, {{text_2: varExport.Content}}).link)'],
             'Notify(varExport.FileName & " is saved. Choose Open file to see it.", NotificationType.Success)')
    return button(name, 'If(varBusy, "Working...", "Export to Excel")', on, width, look, DisplayMode=f"If(varBusy || !({ready}), DisplayMode.Disabled, DisplayMode.Edit)", **p)
def note(name, body, **p): return text(name, body, "Parent.Width", 10, 24, "ColorMute", **p)

# ---------- dashboard ----------
def dashboard():
    load_ = """Set(varBusy, true);
IfError(Set(varDash, ParseJSON(Environment.ewt_GetDashboard({Year: Value(Coalesce(varYear, Text(Year(Today()), "0")))}).Json)), Notify(Plain(FirstError.Message), NotificationType.Error, 8000));
ClearCollect(colMonths, ForAll(Table(varDash.months) As m, {n: Value(m.Value.month), valid: Value(m.Value.valid), prov: Value(m.Value.provisional)}));
ClearCollect(colWaiting, ForAll(Table(varDash.waiting) As w, {j: Text(w.Value.stage), n: Value(w.Value.count), oldest: Text(w.Value.oldest)}));
Set(varBusy, false)"""
    kpi = lambda k, l: box("dsBox" + l, "Vertical", [text("dsLbl" + l, f'"{l}"', "Parent.Width", 11, 24, "ColorMute"), text("dsNum" + l, f"Text(Coalesce(Value(varDash.{k}), 0), \"#,##0\")", "Parent.Width", 26, 52, weight="Bold")], FillPortions="1", **pad(18, 12))
    # Bars are drawn as HTML, with their numbers above them, so they can be read without color.
    bar = lambda f, c: f"""<td style='vertical-align:bottom;text-align:center;font-size:12px;color:#546562;padding:0 1px'>" & If({f} > 0, Text({f}), "") & "<div style='background:{c};border-radius:3px 3px 0 0;height:" & Round({f} / Max(1, Max(colMonths, Max(valid, prov))) * 200, 0) & "px'></div></td>"""
    month = "<td style='vertical-align:bottom;padding:0 3px'><table style='width:100%;border-collapse:collapse;table-layout:fixed;border-bottom:1px solid #93a7a4'><tr style='height:224px'>" + bar("c.valid", "#00736d") + bar("c.prov", "#f0a400") + """</tr></table><div style='text-align:center;font-size:13px;color:#546562;padding-top:4px'>" & Text(Date(2024, c.n, 1), "mmm") & "</div></td>"""
    key = lambda c, l: f"<span style='display:inline-block;width:12px;height:12px;background:{c};border-radius:3px'></span> {l} &nbsp; "
    chart = '"' + "<div style='font-size:14px;margin-bottom:8px'>" + key("#00736d", "Valid") + key("#f0a400", "Provisional") + "</div><table style='width:100%;border-collapse:collapse;table-layout:fixed'><tr>\" & Concat(Sort(colMonths, n) As c, \"" + month + "\") & \"</tr></table>\""
    go = "Set(gblQueue, LookUp(Queues, j = ThisItem.j).k); Set(gblJump, true); Navigate(ApprovalsScreen)"
    waiting = ctl("galWaiting", "Gallery", dict(Items="colWaiting", TemplateSize="58", TemplatePadding="0", FillPortions="1", LayoutMinHeight="60", LayoutMinWidth="0", ShowScrollbar="true", TabIndex="0", AccessibleLabel='"Waiting now"'), [
        box("dsWaitRow", "Horizontal", [box("dsWaitText", "Vertical", [button("dsWaitOpen", "LookUp(Queues, j = ThisItem.j).t", go, "Parent.Width", "link", Align="Align.Left", PaddingLeft="0", Width="Parent.Width", Height="36", LayoutMinHeight="36"),
            text("dsWaitOld", 'If(IsBlank(ThisItem.oldest), "Nothing waiting", "Oldest scanned " & Text(DateValue(ThisItem.oldest, "en-US"), "dd-mmm-yyyy"))', "Parent.Width", 10, 20, "ColorMute")], FillPortions="1"),
            text("dsWaitNum", "Text(ThisItem.n)", 70, 18, 44, weight="Bold", Align="Align.Right")], Width="Parent.TemplateWidth", Height="Parent.TemplateHeight", LayoutGap="8", LayoutAlignItems="LayoutAlignItems.Center", PaddingRight="24")], "Vertical")
    return screen("DashboardScreen", "ds", "Dashboard", load_, [heading("ds", "Dashboard"),
        box("dsFilters", "Horizontal", [drop("ddDashYear", '"Year scanned"', "Years", "ThisItem.Value", "First(Years)", "Set(varYear, Self.Selected.Value);\n" + load_, 160)], Height="66"),
        box("dsKpis", "Horizontal", [kpi(k, l) for k, l in (("loaded", "Loaded"), ("valid", "Valid"), ("provisional", "Provisional"), ("rejected", "Rejected"), ("completed", "Completed"))], Height="104", **PANEL),
        box("dsBody", "Horizontal", [panel("dsChart", [text("dsChartTitle", '"Certificates scanned per month"', "Parent.Width", 13, 30, weight="Semibold"), html_n("htmChart", chart)], FillPortions="2", LayoutOverflowY="LayoutOverflow.Scroll"),
            panel("dsWait", [text("dsWaitTitle", '"Waiting now, from any year"', "Parent.Width", 13, 30, weight="Semibold"), waiting], FillPortions="1")], FillPortions="1", LayoutGap="12")])

# ---------- intake ----------
OPEN_CERT = lambda id_: f"Set(varId, {id_}); Navigate(ReviewScreen)"
def intake():
    unpaired = "ThisItem.'Status (ewt_status)' = [@'Intake status'].Unpaired && HasRole(\"TaxUser\")"
    kind = "Switch(ThisItem.'Status (ewt_status)', [@'Intake status'].Ready, \"good\", [@'Intake status'].Failed, \"bad\", [@'Intake status'].Duplicate, \"warn\", [@'Intake status'].Unpaired, \"warn\", \"none\")"
    items = "Sort(Filter('Intake files', StartsWith('File name', txtFile.Text), ddIntake.Selected.any || 'Status (ewt_status)' = ddIntake.Selected.v), 'Created On', SortOrder.Descending)"
    found = "LookUp(Certificates, 'Control number' = Trim(txtPair.Text))"
    pair = f"With({{c: {found}}}, If(IsBlank(c), Notify(\"There is no certificate with that control number.\", NotificationType.Error),\n" + act("Environment.ewt_PairSupportForm({IntakeFileId: Text(varPair.'Intake file'), CertificateId: Text(c.Certificate)})", "Refresh('Intake files'); Notify(varPair.'File name' & \" was paired with \" & c.'Control number' & \".\", NotificationType.Success); Set(varPair, Blank()); Reset(txtPair)") + "))"
    chosen = "CountRows(attScans.Attachments)"
    # Runs as the person uploading, so SharePoint records them as the uploader. One bad file does not stop the others.
    send = f"""Set(varBusy, true);
Set(varSent, ForAll(attScans.Attachments As a, {{name: a.DisplayName, link: IfError({SAVE_FLOW}.Run(If(ddKind.Selected.Value = "Support forms", "support", "2307"), a.DisplayName, {{file: {{name: a.DisplayName, contentBytes: a.Value}}}}).link, "")}}));
If(IsEmpty(Filter(varSent, link = "")), Notify(CountRows(varSent) & If(CountRows(varSent) = 1, " file uploaded.", " files uploaded."), NotificationType.Success); Reset(attScans), Notify("Not uploaded: " & Concat(Filter(varSent, link = ""), name, ", ") & ". Try these again.", NotificationType.Error, 10000));
Set(varBusy, false)"""
    return screen("IntakeScreen", "in", "Intake", "Set(varPair, Blank()); Refresh('Intake files')", [heading("in", "Intake", button("inRefresh", '"Refresh"', "Refresh('Intake files')", 110)),
        panel("inUpload", [text("inUploadTitle", '"Upload 2307 certificates or support forms"', "Parent.Width", 13, 28, weight="Semibold"),
            box("inUploadRow", "Horizontal", [
                ctl("attScans", "ModernAttachments", dict(AcceptedFileTypes='[".pdf", ".png", ".jpg", ".jpeg"]', MaxAttachments="10", MaxAttachmentSize="20", AccessibleLabel='"Scans to upload"', DropZoneText='"Drop scans here, or click to browse"', NoAttachmentsText='"No files chosen"', DropShadow="DropShadow.None", BasePaletteColor="ColorTeal", Height="150", FillPortions="1", LayoutMinWidth="0", LayoutMinHeight="150")),
                box("inUploadSide", "Vertical", [drop("ddKind", '"These files are"', '["2307 certificates", "Support forms"]', "ThisItem.Value", '{Value: "2307 certificates"}', "false"),
                    button("inUploadGo", f'If(varBusy, "Working...", "Upload " & {chosen})', send, 160, "primary", DisplayMode=f"If(varBusy || {chosen} = 0, DisplayMode.Disabled, DisplayMode.Edit)")], Width="250", LayoutGap="8")], Height="150", LayoutGap="16"),
            note("inUploadNote", '"Automatic reading is off. Scans are saved in SharePoint but not read yet."', Visible="!ReadingOn")], Height="If(ReadingOn, 226, 258)", Visible='HasRole("TaxUser") || HasRole("Admin")'),
        panel("inPair", [box("inPairRow", "Horizontal", [field("txtPair", "\"Control number of the 2307 for \" & varPair.'File name'", "ModernTextInput", dict(Placeholder='"Example: 1226-00001"', MaxLength="20")),
            button("inPairGo", '"Pair"', pair, 100, "primary", DisplayMode="If(varBusy || IsBlank(Trim(txtPair.Text)), DisplayMode.Disabled, DisplayMode.Edit)"), button("inPairNo", '"Cancel"', "Set(varPair, Blank()); Reset(txtPair)", 100)], Height="66", LayoutGap="10", LayoutAlignItems="LayoutAlignItems.End")], Height="94", Visible="!IsBlank(varPair)"),
        box("inFilters", "Horizontal", [field("txtFile", '"File name starts with"', "ModernTextInput", dict(Type="TextInputType.Search", Placeholder='"Search"', TriggerOutput="TriggerOutput.Delayed")),
            drop("ddIntake", '"Status"', "IntakeFilters", "ThisItem.t", "First(IntakeFilters)", "false", 200)], Height="66", LayoutGap="12"),
        table("in", items, [("Name", "File", 22, "ThisItem.'File name'"), ("On", "Received", 110, "Text(ThisItem.'Created On', \"dd-mmm-yyyy\")", "N"),
            ("No", "Control number", 120, button("inOpen", "ThisItem.Certificate.'Control number'", OPEN_CERT("ThisItem.Certificate.Certificate"), 116, "link", Align="Align.Left", PaddingLeft="0", Visible="!IsBlank(ThisItem.Certificate)")),
            ("Type", "Type", 110, "If(ThisItem.'Support form' = 'Support form (Intake files)'.Yes, \"Support form\", \"2307\")", "N"), ("St", "Status", 104, tag("inTag", "Text(ThisItem.'Status (ewt_status)')", kind, 100)),
            ("Why", "Detail", 40, "ThisItem.Detail", "N", "W"), ("Act", "Action", 90, button("inPairOpen", '"Pair"', "Set(varPair, ThisItem); Reset(txtPair)", 84, AccessibleLabel="\"Pair \" & ThisItem.'File name'", Visible=unpaired))], '"No files match."', 76)])

# ---------- recon ----------
def recon():
    rows = "Filter('Recon results', 'Recon batch'.'Recon batch' = ddBatch.Selected.'Recon batch'%s)"
    count = lambda n: f"CountRows({rows % (f', Result = [@{chr(39)}Recon result{chr(39)}].{chr(39)}{n}{chr(39)}')})"
    kpi = lambda p, n: box("rcBox" + p, "Vertical", [text("rcLbl" + p, f'"{n}"', "Parent.Width", 11, 24, "ColorMute"), text("rcNum" + p, f"Text({count(n)}, \"#,##0\")", "Parent.Width", 24, 48, weight="Bold")], FillPortions="1", **pad(18, 10))
    one = "!IsBlank(ThisItem.'Control numbers') && !(\",\" in ThisItem.'Control numbers')"
    kind = "Switch(ThisItem.Result, [@'Recon result'].Matched, \"good\", [@'Recon result'].'Amount difference', \"bad\", [@'Recon result'].'Pending 2307', \"warn\", \"none\")"
    may = '(HasRole("TaxUser") || HasRole("ArAp"))'
    close = "Set(varImport, false); Reset(attOracle)"
    # The flow only turns the file into text. Dataverse checks the role, reads the file and reconciles it.
    load_ = act(["Set(varOracle, First(attOracle.Attachments))", f"Set(varOracleText, {READ_FLOW}.Run({{name: varOracle.DisplayName, contentBytes: varOracle.Value}}).content)", "Set(varImported, Environment.ewt_ImportOracleReport({FileName: varOracle.DisplayName, Content: varOracleText, Year: Value(ddOraYear.Selected.Value), Quarter: Value(ddOraQuarter.Selected.Value)}))"],
        f"Refresh('Recon batches'); Refresh('Recon results'); Reset(ddBatch); {close}; Notify(varImported.Matched & \" matched, \" & varImported.AmountDifference & \" with an amount difference, \" & varImported.Pending & \" pending.\", NotificationType.Success)")
    chosen = "CountRows(attOracle.Attachments)"
    upload = [panel("rcImport", [box("rcImportRow", "Horizontal", [
        ctl("attOracle", "ModernAttachments", dict(AcceptedFileTypes='[".xlsx"]', MaxAttachments="1", MaxAttachmentSize="20", AccessibleLabel='"Oracle report"', DropZoneText='"Drop the Oracle CWT report here, or click to browse"', NoAttachmentsText='"No file chosen"', DropShadow="DropShadow.None", BasePaletteColor="ColorTeal", Height="200", FillPortions="1", LayoutMinWidth="0", LayoutMinHeight="200")),
        box("rcImportSide", "Vertical", [drop("ddOraYear", '"Year"', "Years", "ThisItem.Value", "First(Years)", "false"), drop("ddOraQuarter", '"Quarter"', '["1", "2", "3", "4"]', "ThisItem.Value", "{Value: Text(RoundUp(Month(Today()) / 3, 0))}", "false"),
            box("rcImportActs", "Horizontal", [button("rcImportGo", 'If(varBusy, "Working...", "Import")', load_, 130, "primary", DisplayMode=f"If(varBusy || {chosen} <> 1, DisplayMode.Disabled, DisplayMode.Edit)"), button("rcImportNo", '"Cancel"', close, 100)], Height="44", LayoutGap="10")], Width="250", LayoutGap="8")], Height="200", LayoutGap="16")], Height="230", Visible="varImport")]
    start = button("rcUpload", '"Upload Oracle report"', "Set(varImport, true)", 190, "primary", Visible=may)
    return screen("ReconScreen", "rc", "Recon", "Refresh('Recon batches'); Set(varImport, false); Set(varLink, \"\")", [heading("rc", "Oracle reconciliation", open_button("rcOpenFile"), start, export_button("rcExport", "recon", "JSON({batchId: Text(ddBatch.Selected.'Recon batch')}, JSONFormat.Compact)", "!IsBlank(ddBatch.Selected)")),
        *upload,
        box("rcFilters", "Horizontal", [drop("ddBatch", '"Oracle report"', "Sort('Recon batches', 'Created On', SortOrder.Descending)", "ThisItem.Name & \", Q\" & ThisItem.Quarter & \" \" & ThisItem.Year", "First(Sort('Recon batches', 'Created On', SortOrder.Descending))", "false"),
            drop("ddResult", '"Result"', "ResultFilters", "ThisItem.t", "First(ResultFilters)", "false", 220)], Height="66", LayoutGap="12"),
        box("rcKpis", "Horizontal", [kpi("Ok", "Matched"), kpi("Diff", "Amount difference"), kpi("Wait", "Pending 2307")], Height="96", **PANEL),
        table("rc", f'SortByColumns({rows % ", ddResult.Selected.any || Result = ddResult.Selected.v"}, "ewt_name", SortOrder.Ascending)', [("Ref", "Reference number", 16, "ThisItem.'Reference number'"), ("Who", "Customer", 22, "ThisItem.'Trading partner'"), ("Ora", "Oracle CWT", 13, "Money(ThisItem.'Oracle CWT')", "R"),
            ("Sup", "Support CWT", 14, "Money(ThisItem.'Support form CWT')", "R"), ("Dif", "Difference", 12, "Money(ThisItem.Difference)", "R"), ("Res", "Result", 144, tag("rcTag", "Text(ThisItem.Result)", kind, 140)),
            ("Cert", "Certificates", 150, button("rcOpen", "If(IsBlank(ThisItem.'Control numbers'), \"Not received\", ThisItem.'Control numbers')", OPEN_CERT("LookUp(Certificates, 'Control number' = ThisItem.'Control numbers').Certificate"), 146, "link", Align="Align.Left", PaddingLeft="0", DisplayMode=f"If({one}, DisplayMode.Edit, DisplayMode.Disabled)"))],
            "If(IsEmpty('Recon batches'), \"No Oracle report has been uploaded yet.\", \"No results match.\")")])

# ---------- reports ----------
def reports():
    tabs = ["SAWT files", "Support form summary", "Valid and provisional", "Customized", "Date logic"]
    on = lambda *i: "(" + " || ".join(f'tabReport.Selected.Value = "{tabs[n]}"' for n in i) + ")"
    ready = "Filter(Certificates, Stage = [@Stage].Completed, 'SAWT year' = Value(ddSawtYear.Selected.Value), 'SAWT quarter' = ThisItem.Value, Company.Company = ddCompany.Selected.Company)"
    may = " || ".join(f'HasRole("{r}")' for r in ("TaxUser", "Approver1", "Approver2", "Approver3", "Admin"))
    q = '"Q" & ThisItem.Value & " " & ddSawtYear.Selected.Value'
    run = f"""If(Confirm("This makes a new SAWT file for " & {q} & ". Earlier versions are kept.", {{Title: "Run the SAWT report?", ConfirmButton: "Run report", CancelButton: "Cancel"}}),
""" + act("Set(varResult3, Environment.ewt_GenerateSawt({LegalEntityId: Text(ddCompany.Selected.Company), Year: Value(ddSawtYear.Selected.Value), Quarter: ThisItem.Value}))", "Refresh('SAWT runs'); Set(varFile, {name: varResult3.FileName, content: varResult3.Content}); Notify(varResult3.FileName & \" is ready.\", NotificationType.Success)") + ")"
    period = "'Scan date' >= dpRepFrom.SelectedDate && 'Scan date' <= dpRepTo.SelectedDate"
    vp = f"SortByColumns(Filter(Certificates, {period}, Validation <> [@Validation].Invalid, Stage <> [@Stage].Extracting), \"ewt_scandate\", SortOrder.Ascending, \"ewt_name\", SortOrder.Ascending)"
    wrong = "If(dpRepFrom.SelectedDate > dpRepTo.SelectedDate, \"The From date is after the To date.\", dpRepTo.SelectedDate >= DateAdd(dpRepFrom.SelectedDate, 1, TimeUnit.Years), \"Choose a period of one year or less.\", \"\")"
    opts = "JSON({from: Text(dpRepFrom.SelectedDate, \"yyyy-mm-dd\"), to: Text(dpRepTo.SelectedDate, \"yyyy-mm-dd\"), dateColumn: ddDateCol.Selected.k, columns: ForAll(Filter(ReportColumns, k in colPickCols.k), k)}, JSONFormat.Compact & JSONFormat.FlattenValueTables)"
    count = act(f'Set(varResult4, Environment.ewt_ExportReport({{Report: "custom", OptionsJson: {opts}}}))', 'Set(varRows, Text(varResult4.RowCount, "#,##0") & If(varResult4.RowCount = 1, " row", " rows") & " in this report")')
    save = "Patch('Saved reports', Coalesce(LookUp('Saved reports', Name = Trim(txtRepName.Text)), Defaults('Saved reports')), {Name: Trim(txtRepName.Text), Columns: Concat(Filter(ReportColumns, k in colPickCols.k), k, \",\"), 'Date column': ddDateCol.Selected.k})"
    save = f"IfError({save}, Notify(Plain(FirstError.Message), NotificationType.Error), Notify(\"Settings saved as \" & Trim(txtRepName.Text) & \".\", NotificationType.Success); Reset(txtRepName))"
    open_ = "If(!IsBlank(Self.Selected), Set(varSaved, Self.Selected); ClearCollect(colPickCols, ForAll(Split(varSaved.Columns, \",\"), {k: Value})); Set(varDateCol, varSaved.'Date column'); Reset(ddDateCol); Set(varRows, \"\"))"
    drop_saved = "If(Confirm(\"Delete the saved settings \" & varSaved.Name & \"?\", {Title: \"Delete saved settings?\", ConfirmButton: \"Delete\", CancelButton: \"Cancel\"}), IfError(Remove('Saved reports', varSaved), Notify(Plain(FirstError.Message), NotificationType.Error), Set(varSaved, Blank()); Reset(ddSaved)))"
    picks = ctl("galCols", "Gallery", dict(Items="ReportColumns", WrapCount=f"If({WIDE}, 4, 2)", TemplateSize="44", TemplatePadding="0", Height=f"If({WIDE}, 220, 396)", FillPortions="0", LayoutMinHeight="100", LayoutMinWidth="0", ShowScrollbar="false", TabIndex="0", AccessibleLabel='"Columns to include"'), [
        ctl("chkCol", "ModernCheckbox", dict(Label="ThisItem.t", AccessibleLabel="ThisItem.t", Default="ThisItem.k in colPickCols.k", OnCheck="If(!(ThisItem.k in colPickCols.k), Collect(colPickCols, {k: ThisItem.k})); Set(varRows, \"\")", OnUncheck="RemoveIf(colPickCols, k = ThisItem.k); Set(varRows, \"\")",
            Width="Parent.TemplateWidth", Height="44", Size="11", Color="ColorInk", BasePaletteColor="ColorTeal"))], "Vertical")
    day = lambda c: f"Text(Date(2024, RoundDown(ThisItem.'{c}' / 100, 0), Mod(ThisItem.'{c}', 100)), \"mmmm d\")"
    save_sawt = 'Set(varLink, "");\n' + act(f'Set(varLink, {SAVE_FLOW}.Run("sawt", varFile.name, {{text_2: varFile.content}}).link)', 'Notify(varFile.name & " is saved. Choose Open file to download it.", NotificationType.Success)')
    init = 'ClearCollect(colPickCols, ForAll(FirstN(ReportColumns, 10), {k: k}))'
    return screen("ReportsScreen", "rp", "Reports", f'If(IsEmpty(colPickCols), {init}); If(IsBlank(varDateCol), Set(varDateCol, "extractDate")); Set(varFile, Blank()); Set(varRows, ""); Set(varLink, "")', [heading("rp", "Reports", open_button("rpOpenFile")),
        ctl("tabReport", "ModernTabList", dict(Items="[" + ", ".join(f'"{t}"' for t in tabs) + "]", ItemDisplayText="ThisItem.Value", OnSelect="Set(varFile, Blank())", Size="11", Height="44", Width="Parent.Width", LayoutMinWidth="0", LayoutMinHeight="44", FillPortions="0", BasePaletteColor="ColorTeal", AccessibleLabel='"Reports"')),
        box("rpQuarterRow", "Horizontal", [drop("ddCompany", '"Company"', "Companies", "ThisItem.Name", "First(Companies)", "false"), drop("ddSawtYear", '"SAWT year"', "Years", "ThisItem.Value", "First(Years)", "false", 160),
            text("rpOnly", '"Fully approved certificates only"', 230, 10, 44, "ColorMute", AlignInContainer="AlignInContainer.End")], Height="66", LayoutGap="12", Visible=on(0, 1)),
        table("rq", "Sequence(4)", [("Q", "Quarter", 14, '"Quarter " & ThisItem.Value'), ("N", "Certificates ready", 14, f"Text(CountRows({ready}), \"#,##0\")", "R"), ("B", "Tax base", 18, f"Money(Sum({ready}, 'Tax base'))", "R"), ("T", "Tax withheld", 18, f"Money(Sum({ready}, 'Tax withheld'))", "R"),
            ("A", "Action", 156, box("rqActs", "Horizontal", [button("rqRun", '"Run report"', run, 140, DisplayMode=f"If(varBusy || !({may}) || CountRows({ready}) = 0, DisplayMode.Disabled, DisplayMode.Edit)", AccessibleLabel=f'"Run the SAWT report for " & {q}', Visible=on(0)),
                export_button("rqExport", "support", "JSON({year: Value(ddSawtYear.Selected.Value), quarter: ThisItem.Value}, JSONFormat.Compact)", f"CountRows({ready}) > 0", 146, Visible=on(1), AccessibleLabel=f'"Export the support form summary for " & {q}')], FillPortions="1", LayoutAlignItems="LayoutAlignItems.Center"))], '"No quarters to show."', FillPortions="0", Height="252", Visible=on(0, 1)),
        text("rpFilesTitle", '"Generated files"', "Parent.Width", 13, 30, weight="Semibold", Visible=on(0) + " && IsBlank(varFile)"),
        table("rf", "Sort('SAWT runs', 'Generated on', SortOrder.Descending)", [("On", "Generated", 150, "Text(ThisItem.'Generated on', \"dd-mmm-yyyy hh:mm\")"), ("Nm", "File name", 24, "ThisItem.'File name'"), ("Ver", "Version", 80, '"V" & ThisItem.Version'), ("Ln", "Lines", 70, "Text(ThisItem.Lines)", "R"), ("Tx", "Tax withheld", 14, "Money(ThisItem.'Tax withheld')", "R"),
            ("Act", "Action", 110, button("rfView", '"View file"', "Set(varFile, {name: ThisItem.'File name', content: ThisItem.'File content'})", 104, AccessibleLabel="\"View \" & ThisItem.'File name'"))], '"No SAWT file has been generated yet."', Visible=on(0) + " && IsBlank(varFile)"),
        panel("rpFile", [box("rpFileRow", "Horizontal", [text("rpFileName", "varFile.name", None, 13, 44, weight="Semibold", FillPortions="1"), button("rpFileSave", '"Download"', save_sawt, 120, DisplayMode="If(varBusy, DisplayMode.Disabled, DisplayMode.Edit)"), button("rpFileCopy", '"Copy text"', 'Copy(varFile.content); Notify("Copied.", NotificationType.Success)', 120), button("rpFileClose", '"Close"', "Set(varFile, Blank())", 90)], Height="44", LayoutGap="10"),
            ctl("txtFileView", "ModernTextInput", dict(Type="TextInputType.Multiline", Default="varFile.content", DisplayMode="DisplayMode.View", AccessibleLabel='"SAWT file content"', Font="Font.'Courier New'", Size="10", Width="Parent.Width", FillPortions="1", LayoutMinWidth="0", LayoutMinHeight="120", Color="ColorInk"))], FillPortions="1", Visible=on(0) + " && !IsBlank(varFile)"),
        panel("rpCols", [text("rpColsTitle", '"Columns"', "Parent.Width", 13, 28, weight="Semibold"), picks], Height=f"If({WIDE}, 276, 452)", Visible=on(3)),
        box("rpPeriod", "Horizontal", [box("rpDateColBox", "Horizontal", [drop("ddDateCol", '"Date used"', "DateColumns", "ThisItem.t", "LookUp(DateColumns, k = varDateCol)", 'Set(varRows, "")')], Width="180", Visible=on(3)),
            field("dpRepFrom", '"From"', "ModernDatePicker", dict(DefaultDate="Date(Year(Today()), Month(Today()), 1)", Format="DatePickerFormat.Short", OnChange='Set(varRows, "")'), 170), field("dpRepTo", '"To"', "ModernDatePicker", dict(DefaultDate="Today()", Format="DatePickerFormat.Short", OnChange='Set(varRows, "")'), 170),
            button("rpCount", '"Count rows"', count, 130, DisplayMode=f'If(varBusy || IsEmpty(colPickCols) || {wrong} <> "", DisplayMode.Disabled, DisplayMode.Edit)', Visible=on(3)), export_button("rpExport", f'" & If({on(3)}, "custom", "validity") & "', opts, f'{wrong} = "" && !({on(3)} && IsEmpty(colPickCols))', 150, "primary")], Height="66", LayoutGap="12", LayoutAlignItems="LayoutAlignItems.End", Visible=on(2, 3)),
        text("rpMsg", f'If({wrong} <> "", {wrong}, {on(3)}, varRows, "")', "Parent.Width", 11, 24, f'If({wrong} <> "", ColorRed, ColorInk)', "Semibold", Visible=f'{on(2, 3)} && ({wrong} <> "" || ({on(3)} && varRows <> ""))'),
        panel("rpSave", [box("rpSaveRow", "Horizontal", [drop("ddSaved", '"Open saved settings"', "SortByColumns('Saved reports', \"ewt_name\", SortOrder.Ascending)", "ThisItem.Name", "Blank()", open_), button("rpDelete", '"Delete"', drop_saved, 90, "danger", DisplayMode="If(IsBlank(varSaved), DisplayMode.Disabled, DisplayMode.Edit)"),
            field("txtRepName", '"Save these settings as"', "ModernTextInput", dict(Placeholder='"Name"', MaxLength="200")), button("rpSaveGo", '"Save"', save, 90, DisplayMode="If(IsBlank(Trim(txtRepName.Text)) || IsEmpty(colPickCols), DisplayMode.Disabled, DisplayMode.Edit)")], Height="66", LayoutGap="10", LayoutAlignItems="LayoutAlignItems.End")], Height="94", Visible=on(3)),
        table("rv2", vp, [("No", "Control number", 116, button("rv2Open", "ThisItem.'Control number'", OPEN_CERT("ThisItem.Certificate"), 112, "link", Align="Align.Left", PaddingLeft="0")), ("On", "Extract date", 104, "Text(ThisItem.'Scan date', \"dd-mmm-yyyy\")"), ("Who", "Customer", 24, "ThisItem.'Payor name'"),
            ("B", "Tax base", 13, "Money(ThisItem.'Tax base')", "R"), ("T", "Tax withheld", 13, "Money(ThisItem.'Tax withheld')", "R"), ("V", "Validation", 104, tag("rv2Tag", "Text(ThisItem.Validation)", VALID_KIND("ThisItem.Validation"), 100)), ("S", "Stage", 16, "Text(ThisItem.Stage)", "N")], '"No valid or provisional certificates in this period."', Visible=on(2)),
        table("rd", "SortByColumns('Date rules', \"ewt_fromday\", SortOrder.Ascending, \"ewt_period\", SortOrder.Ascending)", [("F", "Scanned from", 14, day("From (MMDD)")), ("U", "Until", 14, day("Until (MMDD)")), ("P", "2307 period", 16, "Text(ThisItem.'2307 period')"),
            ("G", "Goes to", 26, "\"Q\" & ThisItem.Quarter & If(ThisItem.'Year offset' < 0, \" of the prior year\", \" of the current year\")")], '"No date rules are loaded."', Visible=on(4))])

# ---------- users ----------
WHO = [("Tax User", "Upload, correct extracted data, submit, run reports"), ("AR/AP", "Follow up returned and pending certificates with customers"), ("Approver 1", "Tax Approver: first approval, reject to AR/AP"), ("Approver 2", "Tax Sr. Manager: second approval, reject to Tax User"),
       ("Approver 3", "Controller: final approval, reject to Tax User"), ("Admin", "Upload, edit user details and notifications, run reports"), ("Super Admin", "View everything, change nothing")]
def users():
    is_on = "ThisItem.'Email notifications' = 'Email notifications (User profiles)'.Yes"
    flip = f"IfError(Patch('User profiles', ThisItem, {{'Email notifications': If({is_on}, 'Email notifications (User profiles)'.No, 'Email notifications (User profiles)'.Yes)}}), Notify(Plain(FirstError.Message), NotificationType.Error))"
    add = """Set(varUser, LookUp(Users, 'Primary Email' = Trim(txtMail.Text))); Set(varUserId, varUser.User);
If(IsBlank(varUserId), Notify("No user in this environment has that email.", NotificationType.Error), !IsBlank(LookUp('User profiles', User.User = varUserId)), Notify(varUser.'Full Name' & " is already in the list.", NotificationType.Warning),
IfError(Patch('User profiles', Defaults('User profiles'), {Name: varUser.'Full Name', User: varUser, 'Email notifications': 'Email notifications (User profiles)'.Yes}), Notify(Plain(FirstError.Message), NotificationType.Error), Notify(varUser.'Full Name' & " will get the daily email.", NotificationType.Success); Reset(txtMail)))"""
    roles = "\"<table style='width:100%;border-collapse:collapse;font-size:14px'>" + "".join(f"<tr><td style='border-top:1px solid #d3dedc;padding:7px 12px 7px 0;white-space:nowrap;width:120px'><b>{a}</b></td><td style='border-top:1px solid #d3dedc;padding:7px 0'>{b}</td></tr>" for a, b in WHO) + "</table>\""
    admin = 'HasRole("Admin")'
    return screen("UsersScreen", "us", "Users", "", [heading("us", "Users", text("usOnly", '"Only Admins can edit"', 200, 10, 44, "ColorMute", Align="Align.Right", Visible=f"!{admin}")),
        note("usNote", '"People here can get one email each working morning about what is waiting for them."'),
        box("usAdd", "Horizontal", [field("txtMail", '"Add a person by email address"', "ModernTextInput", dict(Placeholder='"name@company.com"', MaxLength="200")), button("usAddGo", '"Add"', add, 90, "primary", DisplayMode="If(IsBlank(Trim(txtMail.Text)), DisplayMode.Disabled, DisplayMode.Edit)")], Height="66", LayoutGap="10", LayoutAlignItems="LayoutAlignItems.End", Visible=admin),
        table("us", "SortByColumns('User profiles', \"ewt_name\", SortOrder.Ascending)", [("Nm", "Name", 20, "ThisItem.Name"), ("Ml", "Email", 26, "ThisItem.User.'Primary Email'"), ("Nt", "Email notifications", 150, f'If({is_on}, "On", "Off")'),
            ("Act", "Action", 120, button("usFlip", f'If({is_on}, "Turn off", "Turn on")', flip, 110, AccessibleLabel=f'If({is_on}, "Turn off", "Turn on") & " emails for " & ThisItem.Name', Visible=admin))], '"Nobody is in the list yet, so nobody gets the daily email."'),
        panel("usCan", [text("usCanTitle", '"What each role can do"', "Parent.Width", 13, 28, weight="Semibold"), html_n("htmRoles", roles), note("usCanNote", '"IT assigns roles in Power Platform, so they cannot be changed here."')], Height="360")])

def ask():
    # The assistant lives in Teams. An Admin puts its link in Settings; only a Teams link is ever opened.
    ready = 'StartsWith(varAskLink, "https://teams.microsoft.com/")'
    return screen("AskScreen", "ak", "Ask AI", """Set(varAskLink, LookUp(Settings, Name = "AssistantUrl").Value)""", [heading("ak", "Ask AI"), panel("akPanel", [
        text("akHead", f'If({ready}, "Ask the EasyWT Assistant in Teams", "The assistant is not connected yet")', "Parent.Width", 13, 30, weight="Semibold"),
        text("akBody", '"It tells you what is waiting, explains failed checks and prepares Excel reports. It cannot approve, reject or edit a certificate. Answers can be wrong, so check before you decide."', "Parent.Width", 11, 66),
        text("akTry", '"You can ask:" & Char(10) & "What is waiting for me?" & Char(10) & "Why did 0126-00001 fail?" & Char(10) & "Prepare the valid and provisional report for last month."', "Parent.Width", 11, 92),
        button("akOpen", '"Open in Teams"', "Launch(varAskLink)", 150, Visible=ready)], Height="290")])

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
    screens = [dashboard(), intake(), approvals(), review(), recon(), reports(), users(), ask()]; seen = []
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
