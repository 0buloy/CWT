#!/usr/bin/env python3
"""Evaluates the flows' own expressions with made-up inputs. Run: python3 tests/flows_test.py

It covers names, folders, links and dates. It does not replace a real run with SharePoint and Outlook.
"""
import base64, datetime as dt, glob, json, pathlib, re, urllib.parse as u

ROOT = pathlib.Path(__file__).resolve().parents[1]
FLOW = {pathlib.Path(f).name.split("-")[0]: json.load(open(f))["properties"]["definition"] for f in glob.glob(str(ROOT / "solution/src/Workflows/*.json"))}
SETTINGS = {"ewt_ScanSite": "https://sample.sharepoint.com/sites/EasyWT", "ewt_Folder2307": "/EasyWT Scans/2307", "ewt_FolderSupport": "/EasyWT Scans/Support forms", "ewt_FolderFiles": "/EasyWT Files/Exports", "ewt_FolderArchive": "/EasyWT Files/Archive"}
ZONE = dt.timedelta(hours=8)
NET = lambda f: f.replace("yyyy", "%Y").replace("MM", "%m").replace("dd", "%d").replace("HH", "%H").replace("mm", "%M").replace("ss", "%S").replace("T%", "T%")
iso = lambda s: s if isinstance(s, dt.datetime) else dt.datetime.fromisoformat(s.replace("Z", ""))
def add(t, n, unit):
    assert unit == "Month"; t = iso(t); m = t.year * 12 + t.month - 1 + n; return t.replace(year=m // 12, month=m % 12 + 1)
def zone(z): assert z == "Singapore Standard Time"

class Run:
    def __init__(self, now=None, trigger=None, steps=None, items=None): self.now, self.trigger, self.steps, self.loop = now, trigger or {}, steps or {}, items or {}
    def fn(self, name, a):
        F = {"if": lambda c, x, y: x if c else y, "equals": lambda x, y: x == y, "concat": lambda *x: "".join(map(str, x)), "empty": lambda x: not x, "coalesce": lambda *x: next((v for v in x if v is not None), None),
             "toLower": str.lower, "endsWith": str.endswith, "startsWith": str.startswith, "replace": str.replace, "split": str.split, "first": lambda x: x[0], "last": lambda x: x[-1], "length": len, "substring": lambda s, i: s[i:], "string": str,
             "encodeUriComponent": lambda s: u.quote(s, safe=""), "decodeUriComponent": u.unquote, "base64ToBinary": base64.b64decode, "base64": lambda b: base64.b64encode(b.encode() if isinstance(b, str) else b).decode(), "int": int, "sub": lambda x, y: x - y, "mul": lambda x, y: x * y, "mod": lambda x, y: x % y,
             "utcNow": lambda: self.now, "formatDateTime": lambda t, f: iso(t).strftime(NET(f)), "startOfMonth": lambda t: iso(t).replace(day=1, hour=0, minute=0, second=0), "addToTime": add,
             "convertFromUtc": lambda t, z, f=None: (zone(z), (lambda v: v.strftime(NET(f)) if f else v)(iso(t) + ZONE))[1], "convertToUtc": lambda t, z, f: (zone(z), (iso(t) - ZONE).strftime(NET(f).replace("Z", "Z")))[1],
             "triggerBody": lambda: self.trigger, "outputs": lambda n: self.steps[n], "body": lambda n: self.steps[n], "items": lambda n: self.loop, "parameters": lambda n: SETTINGS[re.search(r"\((\w+)\)$", n)[1]]}
        return F[name](*a)
    def text(self, s):
        if s.startswith("@") and not s.startswith("@{"): return self.parse(s[1:])
        return re.sub(r"@\{((?:'[^']*'|[^}'])*)\}", lambda m: str(self.parse(m[1])), s)
    def parse(self, s):
        self.t = re.findall(r"'(?:[^']|'')*'|-?\d+|\w+|\?|[()\[\],]", s); v = self.value(); assert not self.t, self.t; return v
    def value(self):
        x = self.t.pop(0)
        if x[0] == "'": v = x[1:-1].replace("''", "'")
        elif re.fullmatch(r"-?\d+", x): v = int(x)
        else:
            assert self.t.pop(0) == "("; a = []
            while self.t[0] != ")":
                a.append(self.value())
                if self.t[0] == ",": self.t.pop(0)
            self.t.pop(0); v = self.fn(x, a)
        while self.t and self.t[0] in "?[":
            if self.t[0] == "?": self.t.pop(0)
            assert self.t.pop(0) == "["; k = self.value(); assert self.t.pop(0) == "]"; v = v.get(k) if v is not None else None
        return v
    def params(self, action): return {k: self.text(v) if isinstance(v, str) else v for k, v in action["inputs"]["parameters"].items()}

checks = 0
def same(got, want, what):
    global checks; checks += 1
    if got != want: raise SystemExit(f"{what}\n  got  {got!r}\n  want {want!r}")

def save(kind, name, content=None, file=None):
    a = FLOW["EasyWTSavefile"]["actions"]; r = Run("2026-12-22T18:05:09", {"text": kind, "text_1": name, "text_2": content, "file": file and {"name": name, "contentBytes": base64.b64encode(file).decode()}})
    for s in ("Name", "Folder"): r.steps[s] = r.text(a[s]["inputs"])
    return r.params(a["Create_file"]), r.params(a["Find_file"]), r.text(a["Reply"]["inputs"]["body"]["link"])

made, found, link = save("2307", "Scan & 50% #1.pdf", file=b"%PDF")
same((made["folderPath"], made["name"], made["body"]), ("/EasyWT Scans/2307", "20261223-020509 Scan & 50% #1.pdf", b"%PDF"), "upload")
same(link, "https://sample.sharepoint.com/sites/EasyWT/EasyWT%20Scans/2307/20261223-020509%20Scan%20%26%2050%25%20%231.pdf", "upload link")
same(save("support", "a.pdf", file=b"x")[0]["folderPath"], "/EasyWT Scans/Support forms", "support form folder")
same(save("export", "a.xlsx", base64.b64encode(b"PK").decode())[0]["body"], b"PK", "Excel export")
made, found, _ = save("sawt", "Q3_V1.DAT", "H|1\r\nD|2\r\n")
same((made["folderPath"], made["name"], made["body"], found["path"]), ("/EasyWT Files/Exports", "Q3_V1.DAT", b"H|1\r\nD|2\r\n", "/EasyWT Files/Exports/Q3_V1.DAT"), "SAWT file keeps its name")
# The time in front must not look like a control number, or a support form would be paired with the wrong certificate.
same(re.search(r"(?<!\d)\d{4}-\d{5}(?!\d)", save("support", "form.pdf", file=b"x")[0]["name"]), None, "no control number in the time")

scan = FLOW["EasyWTGetscan"]["actions"]
def path(url): r = Run(trigger={"text": url}); return r.params(scan["Get_content"])["path"], all(r.text(x) for x in [f"@startsWith({scan['If_in_our_site']['expression']['startsWith'][0][1:]}, {scan['If_in_our_site']['expression']['startsWith'][1][1:]})"])
same(path(link), ("/EasyWT Scans/2307/20261223-020509 Scan & 50% #1.pdf", True), "a saved link leads back to its file")
same(path("https://sample.sharepoint.com/sites/EasyWT-other/a.pdf")[1], False, "another site is refused")
for end, mime in ((".PDF", "application/pdf"), (".png", "image/png"), (".jpg", "image/jpeg")):
    r = Run(trigger={"text": SETTINGS["ewt_ScanSite"] + "/a" + end}, steps={"Get_content": b"x"}); same(r.text(scan["Reply"]["inputs"]["body"]["content"]), f"data:{mime};base64,eA==", "content type " + end)

arch = FLOW["EasyWTQuarterlyarchive"]["actions"]
for now, start, end, label in (("2027-01-04T18:00:00", "2026-09-30T16:00:00Z", "2026-12-31T16:00:00Z", "2026-10"), ("2026-03-31T17:00:00", "2025-12-31T16:00:00Z", "2026-03-31T16:00:00Z", "2026-01"), ("2026-09-30T15:00:00", "2026-03-31T16:00:00Z", "2026-06-30T16:00:00Z", "2026-04")):
    r = Run(now)
    for s in ("Until", "From", "Label"): r.steps[s] = r.text(arch[s]["inputs"])
    same((r.steps["From"], r.steps["Until"], r.steps["Label"]), (start, end, label), "archive quarter at " + now)
same(r.params(arch["List_certificates"])["$filter"], "ewt_stage eq 256030005 and ewt_lastactivityon ge 2026-03-31T16:00:00Z and ewt_lastactivityon lt 2026-06-30T16:00:00Z", "archive filter")
for each, item, want in (("For_each_certificate", {"ewt_name": "0426-00001", "ewt_documenturl": link}, "2026-04 0426-00001 2307 20261223-020509 Scan & 50% #1.pdf"), ("For_each_form", {"ewt_name": "f", "ewt_certificateid": {"ewt_name": "0426-00001"}, "ewt_documenturl": link}, "2026-04 0426-00001 support 20261223-020509 Scan & 50% #1.pdf")):
    x = each.split("_")[-1]; r.loop = item; r.steps[f"Get_{x}"] = b"scan"; inner = arch[each]["actions"][f"If_scan_{x}"]["actions"]
    same(r.params(inner[f"Copy_{x}"])["name"], want, "archive name"); same(r.params(inner[f"Look_{x}"])["path"], "/EasyWT Files/Archive/" + want, "archive check")
same(Run(trigger={"{FilenameWithExtension}": "<b>&.pdf"}).text(FLOW["EasyWTIntake2307"]["actions"]["If_someone_to_tell"]["actions"]["Tell_admins"]["inputs"]["parameters"]["emailMessage/Body"]).split(" could")[0], "<p>&lt;b>&amp;.pdf", "file name in the failure email")
print(f"{checks} flow checks passed")
