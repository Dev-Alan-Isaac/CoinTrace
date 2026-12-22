"""Carries the old Coin Trace records (number IDs) into the new app's format.

    python tools/convert_old_data.py --out <folder>   preview: writes the converted files there, the data folder is only read
    python tools/convert_old_data.py --apply          writes them into the data folder; the originals are copied aside first

Converts borrowers, loans, deposits and expenses. A file already in the new format is left as it is.
Stops without writing anything when a record cannot be carried over faithfully.
"""

import argparse
import glob
import json
import os
import shutil
import subprocess
import sys
from datetime import datetime
from decimal import Decimal

NOTES = []


class CannotConvert(Exception):
    pass


def read(path):
    with open(path, encoding="utf-8-sig") as f:
        return json.load(f, parse_float=Decimal)


def old_records(folder, name, key):
    """(records, file they came from) in the old format, or (None, None).

    The old format is {"NextId": n, "<key>": [...]}; the new one is a plain list. The live file wins; when there is none,
    the newest copy the new app moved aside (name.bad-<time>) is used.
    """
    live = os.path.join(folder, name)
    if os.path.exists(live):
        candidates = [live]
    else:
        candidates = sorted(glob.glob(glob.escape(live) + ".bad-*"), reverse=True)[:1]
    for path in candidates:
        data = read(path)
        if isinstance(data, dict) and isinstance(data.get(key), list):
            return data[key], os.path.basename(path)
    return None, None


def before_upgrade(folder, name):
    """The newest copy the old app made of a new-format file before turning it into its own format."""
    stem = name.removesuffix(".json")
    found = sorted(glob.glob(os.path.join(glob.escape(folder), stem + ".before-upgrade-*.json")), reverse=True)
    return read(found[0]) if found else []


def day(value):
    return value[:10] if value else None


def stamp(value):
    return value or datetime.now().astimezone().isoformat()


def borrowers(folder):
    """(converted list or None to keep the current file, all borrowers in the new format)."""
    old, source = old_records(folder, "borrowers.json", "Borrowers")
    live = os.path.join(folder, "borrowers.json")
    if os.path.exists(live) and old is None:
        current = read(live)
        NOTES.append(f"borrowers.json is already in the new format: kept ({', '.join(b['Id'] + ' ' + b['Name'] for b in current) or 'empty'})")
        return None, current
    out = []
    for b in old or []:
        extra = [f"{label}: {b[label]}" for label in ("Address", "Contact") if b.get(label)]
        if b["Status"] not in ("Active", "Inactive"):
            NOTES.append(f"borrower {b['Name']}: status {b['Status']} becomes Active")
        out.append({
            "Id": b.get("LegacyId") or f"BR-{b['Id']:04d}",
            "Name": b["Name"],
            "Status": "Inactive" if b["Status"] == "Inactive" else "Active",
            "Notes": "\n".join([t for t in [b.get("Notes", "")] + extra if t]),
            "Created": stamp(b.get("CreatedAt")),
            "Updated": stamp(b.get("CreatedAt")),
        })
    if old is not None:
        NOTES.append(f"borrowers: {len(out)} from {source}")
    return (out if old is not None else None), out


def loans_and_deposits(folder, people):
    live = os.path.join(folder, "loans.json")
    if os.path.exists(live) and isinstance(read(live), list):
        kept = ", ".join(f"{x['Id']} {x['Name']}" for x in read(live)) or "empty"
        NOTES.append(f"loans.json is already in the new format: kept, with its deposits ({kept}). Old copies (loans.json.bad-*) are not merged into it")
        return None, None
    old_loans, loan_source = old_records(folder, "loans.json", "Loans")
    old_deposits, deposit_source = old_records(folder, "deposits.json", "Deposits")
    if old_loans is None:
        if old_deposits:
            raise CannotConvert("there are old deposits but no old loans to put them on")
        return None, None

    deposits = []
    for d in old_deposits or []:
        if d["LoanId"] not in {loan["Id"] for loan in old_loans}:
            raise CannotConvert(f"deposit {d['Id']} ({d['Amount']}) belongs to loan {d['LoanId']}, which is not in {loan_source}")
        when = stamp(d["Date"])
        deposits.append({"Id": f"DP-{d['Id']:04d}", "LoanId": f"LN-{d['LoanId']:04d}", "Date": day(d["Date"]),
                         "Amount": d["Amount"], "Note": d.get("Note", ""), "Created": when, "Updated": when})

    by_id = {p["Id"]: p["Name"] for p in people}
    loans = []
    for loan in old_loans:
        name = f"loan {loan['Id']} {loan['Name']!r}"
        borrower = f"BR-{loan['BorrowerId']:04d}"
        if borrower not in by_id:
            raise CannotConvert(f"{name}: borrower number {loan['BorrowerId']} has no borrower")
        count = loan.get("InstallmentCount") or 1
        if count > 1 and loan.get("Frequency") != "Monthly":
            raise CannotConvert(f"{name}: {loan.get('Frequency')} instalments, the new app only has monthly ones")
        if not loan.get("EndDate"):
            raise CannotConvert(f"{name}: it has no finish date")
        if loan.get("LateFee"):
            raise CannotConvert(f"{name}: it has a late fee, which the new app does not have")
        if loan.get("Notes"):
            NOTES.append(f"{name}: loans have no notes in the new app, this one is dropped: {loan['Notes']}")

        # the old AmountPaid already counts the deposits; the new Paid is only what was paid without one
        deposited = sum((d["Amount"] for d in deposits if d["LoanId"] == f"LN-{loan['Id']:04d}"), Decimal(0))
        paid = loan.get("AmountPaid", Decimal(0)) - deposited
        if paid < 0:
            raise CannotConvert(f"{name}: its deposits ({deposited}) are more than what it says was paid ({loan.get('AmountPaid')})")
        total = loan["Principal"] * (1 + loan["InterestRate"] / 100)
        loans.append({
            "Id": f"LN-{loan['Id']:04d}", "Name": loan["Name"], "BorrowerId": borrower, "Priority": loan["Priority"],
            "Amount": loan["Principal"], "InterestPercent": loan["InterestRate"], "Paid": paid, "Installments": count,
            "Start": day(loan["StartDate"]), "End": day(loan["EndDate"]),
            "PaidOn": day(loan.get("LastPaymentDate")) if loan.get("AmountPaid", 0) >= total else None,
            "Created": stamp(loan["StartDate"]), "Updated": stamp(loan.get("LastPaymentDate") or loan["StartDate"]),
        })
        NOTES.append(f"{name}: {loan['Principal']} at {loan['InterestRate']}% for {by_id[borrower]} ({borrower}), paid {loan.get('AmountPaid')}")

    NOTES.append(f"loans from {loan_source}" + (f", deposits from {deposit_source}" if deposit_source else ""))
    return loans, (deposits if old_deposits is not None else None)


def expenses(folder):
    old, source = old_records(folder, "expenses.json", "Expenses")
    if old is None:
        return None
    earlier = before_upgrade(folder, "expenses.json")
    out = []
    for e in old:
        if e["Repeat"] not in ("None", "Weekly", "Monthly", "Yearly"):
            raise CannotConvert(f"expense {e['Id']}: repeats {e['Repeat']}, which the new app does not have")
        due, paid = day(e["DueDate"]), day(e.get("PaidDate"))
        category = e.get("CustomCategory") or e.get("Name") or e["Category"]
        if category == "Other":
            category = next((x["Category"] for x in earlier if x["DueDate"] == due and x["Amount"] == e["Amount"]), category)
        out.append({
            "Id": f"EX-{e['Id']:04d}", "Category": category, "Amount": e["Amount"], "DueDate": due, "Repeat": e["Repeat"],
            "Status": "Paid" if paid else "Pending", "PaidOn": paid, "Notes": e.get("Notes", ""),
            "AnchorDay": int(due[8:]), "Renewed": bool(paid), "Created": stamp(None), "Updated": stamp(None),
        })
        NOTES.append(f"expense: {category} {e['Amount']} due {due}, {'paid ' + paid if paid else 'pending'}")
    NOTES.append(f"expenses from {source}")
    return out


def convert(folder):
    converted_people, people = borrowers(folder)
    loans, deposits = loans_and_deposits(folder, people)
    files = {"borrowers.json": converted_people, "loans.json": loans, "deposits.json": deposits, "expenses.json": expenses(folder)}
    return {name: records for name, records in files.items() if records is not None}


def write(folder, files):
    os.makedirs(folder, exist_ok=True)
    for name, records in files.items():
        temp = os.path.join(folder, name + ".converting")
        with open(temp, "w", encoding="utf-8") as f:
            json.dump(records, f, indent=2, ensure_ascii=False, default=float)
        os.replace(temp, os.path.join(folder, name))


def app_is_running():
    listed = subprocess.run(["tasklist", "/FI", "IMAGENAME eq CoinTrace.WPF.exe", "/NH"], capture_output=True, text=True)
    return "CoinTrace.WPF" in listed.stdout


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--data", default=os.path.join(os.environ.get("APPDATA", ""), "CoinTrace"), help="the data folder")
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--out", help="preview: write the converted files to this folder")
    mode.add_argument("--apply", action="store_true", help="write the converted files into the data folder")
    args = parser.parse_args()

    if args.apply and app_is_running():
        sys.exit("Coin Trace is open. Close every copy (old and new) first; nothing was changed.")
    if args.out and os.path.abspath(args.out) == os.path.abspath(args.data):
        sys.exit("--out must not be the data folder.")
    try:
        files = convert(args.data)
    except CannotConvert as problem:
        sys.exit(f"Nothing was written: {problem}")

    for note in NOTES:
        print(" -", note)
    if not files:
        print("Nothing in the old format: nothing to do.")
        return

    target = args.data if args.apply else args.out
    if args.apply:
        aside = os.path.join(args.data, f"before-convert-{datetime.now():%Y%m%d-%H%M%S}")
        os.makedirs(aside)
        for name in files:
            path = os.path.join(args.data, name)
            if os.path.exists(path):
                shutil.copy2(path, aside)
        print("Originals copied to", aside)
    write(target, files)
    print("Wrote", ", ".join(f"{n} ({len(r)})" for n, r in files.items()), "to", target)


if __name__ == "__main__":
    main()
