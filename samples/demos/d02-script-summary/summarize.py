import json
import os

payload = json.loads(os.environ.get("RPA_INPUT_JSON", "{}"))
rows = payload.get("Rows") or []

valid = []
invalid = []
total = 0.0
for row in rows:
    customer = str(row.get("Customer") or "").strip()
    amount_raw = str(row.get("Amount") or "").strip()
    try:
        amount = float(amount_raw)
    except ValueError:
        invalid.append(row)
        continue
    if not customer:
        invalid.append(row)
        continue
    valid.append({"Id": row.get("Id"), "Customer": customer, "Amount": amount, "Status": row.get("Status")})
    total += amount

print(json.dumps({
    "validCount": len(valid),
    "invalidCount": len(invalid),
    "totalAmount": round(total, 2),
    "validRows": valid,
    "invalidRows": invalid
}))
