"""Builds sample-data/sample_invoices.csv: 500 made-up invoices with planted mistakes,
and sample_manifest.json: what the checker is expected to find. Run: python tools/make_sample.py
Every company and number here is invented."""
import csv, json, random, re
from datetime import datetime, timedelta
from decimal import Decimal, ROUND_HALF_UP
from pathlib import Path

random.seed(2026)
ROOT = Path(__file__).resolve().parent.parent
TWO = Decimal("0.01")
def money(x): return Decimal(x).quantize(TWO, rounding=ROUND_HALF_UP)

SUPPLIERS = [("C25845632020", "Seri Jati Furniture Works Sdn Bhd", "31001", "13"),
             ("C10293847560", "Lembah Bayu Trading Sdn Bhd", "46900", "10"),
             ("C20880415030", "Tanjung Digital Services Sdn Bhd", "62010", "14")]
BUYERS = [("C30011223340", "Hartamas Interiors Sdn Bhd"), ("C30455667780", "Kenyalang Hotels Sdn Bhd"),
          ("C31200998870", "Pelangi Office Supplies Sdn Bhd"), ("C32766554430", "Mutiara Retail Group Sdn Bhd"),
          ("C33099887760", "Borneo Timber Crafts Sdn Bhd"), ("C34512340090", "Sinar Harapan Clinic Sdn Bhd"),
          ("C35678901230", "Damai Logistics Sdn Bhd"), ("C36123456780", "Rimba Eco Resort Sdn Bhd"),
          ("IG84562077101", "Aiman bin Rahman"), ("IG90211345602", "Lim Mei Ling"), ("IG77340912883", "Priya a/p Suresh")]
ITEMS = [("Teak dining table, 8 seater", "022", 4800), ("Teak coffee table", "022", 1450), ("Office chair, mesh back", "022", 620),
         ("Workstation desk, 1.5 metre", "022", 980), ("Delivery and installation", "022", 350), ("Website maintenance, monthly", "022", 1200),
         ("Laptop computer, 14 inch", "003", 3899), ("Software support hours", "022", 180), ("Meeting room rental, full day", "022", 750)]
TAXES = [("01", 10), ("01", 5), ("02", 8), ("02", 6), ("06", 0)]

def iso(dt): return dt.strftime("%Y-%m-%dT%H:%M:%SZ")

def base(seq):
    sup = SUPPLIERS[seq % 3]
    buyer = random.choice(BUYERS)
    issued = datetime(2026, 11, 1, 1, 0) + timedelta(minutes=random.randint(0, 28 * 24 * 60))
    submitted = issued + timedelta(hours=random.randint(1, 40), minutes=random.randint(0, 59))
    lines = []
    for n in range(1, random.randint(1, 3) + 1):
        desc, cls, price = random.choice(ITEMS)
        qty = random.randint(1, 4)
        ttype, rate = random.choice(TAXES)
        sub = money(Decimal(price) * qty)
        lines.append(dict(LineNumber=n, Classification=cls, Description=desc, Quantity=qty, UnitPrice=money(price), Subtotal=sub,
                          TaxType=ttype, TaxRate=Decimal(rate), TaxAmount=money(sub * rate / 100), TaxExemptionReason=""))
    inv = dict(InvoiceNumber=f"INV-2026-{seq:04d}", TypeCode="01", IssuedAtUtc=issued, SubmittedAtUtc=submitted, Status="Valid",
               SupplierTin=sup[0], SupplierName=sup[1], SupplierMsic=sup[2], SupplierState=sup[3], BuyerTin=buyer[0], BuyerName=buyer[1],
               Currency="MYR", ExchangeRate="", OriginalInvoiceRef="", lines=lines)
    retotal(inv)
    return inv

def retotal(inv):
    inv["TotalExcludingTax"] = sum((l["Subtotal"] for l in inv["lines"]), Decimal(0))
    inv["TotalTax"] = sum((l["TaxAmount"] for l in inv["lines"]), Decimal(0))
    inv["TotalIncludingTax"] = inv["TotalExcludingTax"] + inv["TotalTax"]

def one_line(inv, desc, cls, sub, ttype, rate):
    sub = money(sub)
    inv["lines"] = [dict(LineNumber=1, Classification=cls, Description=desc, Quantity=1, UnitPrice=sub, Subtotal=sub, TaxType=ttype,
                         TaxRate=Decimal(rate), TaxAmount=money(sub * rate / 100), TaxExemptionReason="")]
    retotal(inv)

invoices = [base(s) for s in range(1, 497)]
free = [i for i in range(496) if not (120 <= i <= 157)]
random.shuffle(free)
def take(n): return [invoices[free.pop()] for _ in range(n)]
examples = {}
def note(code, inv): examples.setdefault(code, inv["InvoiceNumber"])

for i in range(120, 158):                                   # CODE-03: one mapping mistake repeated
    invoices[i]["lines"][0]["Classification"] = "45A"; note("CODE-03", invoices[i])
for inv in take(12):                                        # TIME-01
    inv["SubmittedAtUtc"] = inv["IssuedAtUtc"] + timedelta(hours=random.randint(80, 200)); note("TIME-01", inv)
for inv in take(7):                                         # CALC-01
    one_line(inv, "Teak dining table, 8 seater", "022", 4800, "01", 10)
    inv["lines"][0]["TaxAmount"] = money(288); retotal(inv); note("CALC-01", inv)
for inv in take(5):                                         # CALC-02
    inv["TotalIncludingTax"] += Decimal("10.00"); note("CALC-02", inv)
for inv, tin in zip(take(6), ["C1234567891", "12345678", "IGX8456207", "C3001122334012345", "CC30011223340", "SG84562077101"]):
    inv["BuyerTin"] = tin; note("TIN-01", inv)              # TIN-01
for inv in take(3):                                         # CURR-01
    inv["Currency"] = "USD"; inv["ExchangeRate"] = ""; note("CURR-01", inv)
for inv, (cur, rate) in zip(take(4), [("USD", "4.2000"), ("SGD", "3.2500"), ("USD", "4.2000"), ("USD", "0.2381")]):
    inv["Currency"] = cur; inv["ExchangeRate"] = rate       # clean for the offline checks; the last rate looks inverted
for inv in take(4):                                         # EXEMPT-01
    one_line(inv, "Workstation desk, 1.5 metre", "022", 980, "E", 0); note("EXEMPT-01", inv)
for inv in take(5):                                         # exemption with a reason: clean
    one_line(inv, "Workstation desk, 1.5 metre", "022", 980, "E", 0)
    inv["lines"][0]["TaxExemptionReason"] = "Sales Tax (Persons Exempted From Payment Of Tax) Order 2018, Schedule C"
for inv in take(3):                                         # REF-01
    inv["TypeCode"] = "02"; note("REF-01", inv)
for inv in take(6):                                         # credit note with a reference: clean
    inv["TypeCode"] = "02"; inv["OriginalInvoiceRef"] = "INV-2026-%04d" % random.randint(1, 100)
for inv in take(8):                                         # CALC-04
    one_line(inv, "Website maintenance, monthly", "022", 1200, "02", 7); note("CALC-04", inv)
for inv in take(2):                                         # CODE-02
    one_line(inv, "Software support hours", "022", 540, "07", 0); note("CODE-02", inv)
for inv in take(3):                                         # FIELD-01
    inv["BuyerName"] = ""; note("FIELD-01", inv)
for inv in take(2):                                         # TIME-02
    inv["IssuedAtUtc"] = inv["SubmittedAtUtc"] + timedelta(hours=8); note("TIME-02", inv)
def consolidated(inv, submitted, amount=1860):
    inv["BuyerTin"] = "EI00000000010"; inv["BuyerName"] = "General Public"
    inv["IssuedAtUtc"] = datetime(2026, 10, 31, 10, 0); inv["SubmittedAtUtc"] = submitted
    one_line(inv, "Consolidated receipts, October 2026", "004", amount, "06", 0)
for inv in take(3): consolidated(inv, datetime(2026, 11, 5, 2, 30))
for inv in take(2): consolidated(inv, datetime(2026, 11, 9, 3, 0)); note("TIME-03", inv)
for inv in take(2): consolidated(inv, datetime(2026, 11, 4, 6, 15), 12500); note("CONS-01", inv)
inv = take(1)[0]; inv["TypeCode"] = "05"; note("CODE-01", inv)
inv = take(1)[0]; inv["SupplierMsic"] = "4649"; note("CODE-05", inv)
inv = take(1)[0]; inv["SupplierState"] = "Selangor"; note("CODE-04", inv)
for inv in take(12): inv["Status"] = "Cancelled"            # 2.4% cancelled: under the alert level
for src in take(4):                                         # DUP-01: the same invoice sent again a day later
    copy = dict(src); copy["lines"] = [dict(l) for l in src["lines"]]
    copy["IssuedAtUtc"] = src["IssuedAtUtc"] + timedelta(days=1); copy["SubmittedAtUtc"] = src["SubmittedAtUtc"] + timedelta(days=1)
    invoices.append(copy); examples.setdefault("DUP-01", copy["InvoiceNumber"])
assert len(invoices) == 500

COLS = ["InvoiceNumber", "TypeCode", "IssuedAtUtc", "SubmittedAtUtc", "Status", "SupplierTin", "SupplierName", "SupplierMsic", "SupplierState",
        "BuyerTin", "BuyerName", "Currency", "ExchangeRate", "OriginalInvoiceRef", "TotalExcludingTax", "TotalTax", "TotalIncludingTax",
        "LineNumber", "Classification", "Description", "Quantity", "UnitPrice", "Subtotal", "TaxType", "TaxRate", "TaxAmount", "TaxExemptionReason"]
def rows():
    for inv in invoices:
        for line in inv["lines"]:
            row = {**{k: v for k, v in inv.items() if k != "lines"}, **line}
            row["IssuedAtUtc"] = iso(inv["IssuedAtUtc"]); row["SubmittedAtUtc"] = iso(inv["SubmittedAtUtc"])
            yield [str(row[c]) for c in COLS]
for target in [ROOT / "sample-data" / "sample_invoices.csv", ROOT / "src" / "Semak.Web" / "wwwroot" / "sample" / "sample_invoices.csv"]:
    with open(target, "w", newline="", encoding="utf-8") as fh:
        w = csv.writer(fh); w.writerow(COLS); w.writerows(rows())

# ---- An independent re-statement of the rules, used only to write the expected results.
TYPES = {"01", "02", "03", "04", "11", "12", "13", "14"}; TAXT = {"01", "02", "03", "04", "05", "06", "E"}
STATES = {f"{n:02d}" for n in range(1, 18)}; USUAL = {"01": {5, 10}, "02": {6, 8}}
def tin_ok(t):
    return len(t) <= 14 and bool(re.fullmatch(r"IG\d{1,12}", t) or re.fullmatch(r"(CS|C|D|FA|F|PT|TA|TC|TN|TR|TP|J|LE)\d{1,12}0", t) or re.fullmatch(r"EI\d{11}", t))
def cls_ok(c): return bool(re.fullmatch(r"\d{3}", c)) and 1 <= int(c) <= 45
found = []          # (code, invoice index)
for idx, inv in enumerate(invoices):
    f = lambda code: found.append((code, idx))
    if not inv["BuyerName"]: f("FIELD-01")
    if inv["TypeCode"] not in TYPES: f("CODE-01")
    if inv["SupplierState"] not in STATES: f("CODE-04")
    if not re.fullmatch(r"\d{5}", inv["SupplierMsic"]): f("CODE-05")
    for t in (inv["SupplierTin"], inv["BuyerTin"]):
        if not tin_ok(t): f("TIN-01")
    if inv["Currency"] != "MYR" and not inv["ExchangeRate"]: f("CURR-01")
    if inv["TypeCode"] in {"02", "03", "04", "12", "13", "14"} and not inv["OriginalInvoiceRef"]: f("REF-01")
    cons = any(l["Classification"] == "004" for l in inv["lines"])
    for l in inv["lines"]:
        if l["TaxType"] not in TAXT: f("CODE-02")
        if not cls_ok(l["Classification"]): f("CODE-03")
        if l["TaxType"] == "E" and not l["TaxExemptionReason"]: f("EXEMPT-01")
        if l["TaxType"] in {"06", "E"}:
            if abs(l["TaxAmount"]) > TWO: f("CALC-03")
        else:
            if abs(money(l["Subtotal"] * l["TaxRate"] / 100) - l["TaxAmount"]) > TWO: f("CALC-01")
            if l["TaxType"] in USUAL and int(l["TaxRate"]) not in USUAL[l["TaxType"]]: f("CALC-04")
        if cons and inv["Currency"] == "MYR" and l["Subtotal"] + l["TaxAmount"] > 10000: f("CONS-01")
    if abs(sum(l["Subtotal"] for l in inv["lines"]) - inv["TotalExcludingTax"]) > TWO: f("CALC-02")
    if abs(sum(l["TaxAmount"] for l in inv["lines"]) - inv["TotalTax"]) > TWO: f("CALC-02")
    if abs(inv["TotalExcludingTax"] + inv["TotalTax"] - inv["TotalIncludingTax"]) > TWO: f("CALC-02")
    issued, sub = inv["IssuedAtUtc"], inv["SubmittedAtUtc"]
    if issued > sub: f("TIME-02")
    elif cons:
        loc = issued + timedelta(hours=8); nxt = (datetime(loc.year, loc.month, 1) + timedelta(days=32)).replace(day=1)
        if sub + timedelta(hours=8) >= nxt + timedelta(days=7): f("TIME-03")
    elif (sub - issued).total_seconds() / 3600 > 72: f("TIME-01")
seen = {}
for idx, inv in enumerate(invoices):
    if inv["Status"] == "Cancelled": continue
    key = (inv["SupplierTin"], inv["TypeCode"], inv["InvoiceNumber"])
    if key in seen: found.append(("DUP-01", idx))
    else: seen[key] = idx
SEVERITY = {"CALC-04": "Warning", "CONS-01": "Warning"}
worst = {}
by_rule = {}
for code, idx in found:
    by_rule[code] = by_rule.get(code, 0) + 1
    sev = SEVERITY.get(code, "Error")
    if worst.get(idx) != "Error": worst[idx] = sev
manifest = dict(invoices=len(invoices), errorInvoices=sum(1 for v in worst.values() if v == "Error"),
                warningInvoices=sum(1 for v in worst.values() if v == "Warning"),
                cancelled=sum(1 for i in invoices if i["Status"] == "Cancelled"),
                invoiceFindingsByRule=dict(sorted(by_rule.items())), batchFindingsByRule={"PATTERN-02": 1},
                invoiceFindings=len(found), examples=dict(sorted(examples.items())))
(ROOT / "sample-data" / "sample_manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
print(json.dumps(manifest, indent=2))
