#!/usr/bin/env python3
"""Generate the Wasel demo dataset: 10 Egyptian branches, 600 SKUs, one stock snapshot
and 92 days of sales lines. Deterministic: same seed, same files.

The earlier data files were produced in a throwaway sandbox from a public Kaggle
retail dataset and were never committed, so this script regenerates an equivalent
dataset with the same shape (600 SKUs x 10 warehouses, snapshot 2026-09-30, sales
2026-07-01..2026-09-30) and the same column layout the importer expects.
"""
import csv, math, random
from datetime import date, timedelta
from pathlib import Path

SEED = 20261212
OUT = Path(__file__).resolve().parent
rng = random.Random(SEED)

WAREHOUSES = [
    ("BR01", "New Cairo Hypermarket"),
    ("BR02", "Maadi Degla Market"),
    ("BR03", "Nasr City Central"),
    ("BR04", "Heliopolis Roxy Store"),
    ("BR05", "6th of October Hub"),
    ("BR06", "Sheikh Zayed Depot"),
    ("BR07", "Alexandria Smouha Branch"),
    ("BR08", "Giza Dokki Outlet"),
    ("BR09", "Mansoura City Store"),
    ("BR10", "Tanta El Geish Depot"),
]

CATEGORIES = {
    "Beverages & Juices": ["Mango Juice 1L", "Orange Juice 1L", "Cola 330ml Can", "Sparkling Water 600ml",
                            "Guava Nectar 1L", "Instant Coffee 100g", "Black Tea 250g Bags", "Bottled Water 1.5L", "Lemon Mint Drink 1L", "Mango Nectar 250ml"],
    "Dry Grocery & Staples": ["White Rice 5kg", "Pasta Penne 500g", "Sunflower Oil 1.8L", "Sugar 1kg",
                              "Lentils 1kg", "Flour 2kg", "Table Salt 700g", "Tomato Paste 400g", "White Beans 1kg", "Couscous 500g"],
    "Dairy & Chilled": ["Full Cream Milk 1L", "Natural Yoghurt 400g", "White Cheese 500g", "Butter 250g",
                        "Cream 170g", "Labneh 400g", "Halloumi 250g", "Chocolate Milk 200ml", "Plain Yoghurt 1kg", "Cheddar Slices 200g"],
    "Bakery & Fresh": ["Baladi Bread Pack", "Toast White 600g", "Croissant 4pc", "Whole Wheat Bread 500g",
                       "Biscuit Tea 200g", "Wafer Chocolate 40g", "Cake Slice 90g", "Rusk 250g", "Brown Bread 400g", "Muffin Chocolate 80g"],
    "Snacks & Confectionery": ["Potato Chips Salt 90g", "Roasted Peanuts 200g", "Chocolate Bar 60g",
                               "Chewing Gum 10pc", "Caramel Candy 150g", "Salted Crackers 200g",
                               "Date Bar 35g", "Popcorn Microwave 90g", "Corn Puffs 120g", "Marshmallow 100g"],
    "Household & Cleaning": ["Dish Soap 750ml", "Laundry Powder 3kg", "Bleach 1L", "Glass Cleaner 500ml",
                             "Floor Cleaner 1.5L", "Sponge Pack 3pc", "Garbage Bags 30L", "Fabric Softener 1L", "Toilet Cleaner 750ml", "Air Freshener 300ml"],
    "Personal Care": ["Shampoo 400ml", "Bath Soap 120g", "Toothpaste 100ml", "Deodorant 150ml",
                      "Hand Wash 500ml", "Face Tissue 150 Sheets", "Razor Pack 3pc", "Body Lotion 250ml", "Shower Gel 500ml", "Hair Oil 100ml"],
    "Pharma & OTC Health": ["Paracetamol 24 Tablets", "Vitamin C 30 Tablets", "Antiseptic Solution 250ml",
                            "Cotton Wool 100g", "Adhesive Plaster Pack", "ORS Sachet 20pc",
                            "Thermometer Digital", "Face Mask 10pc", "Cough Syrup 120ml", "Eye Drops 10ml"],
    "Frozen Foods": ["Frozen Peas 400g", "Frozen Chicken 900g", "Frozen Beef Burger 4pc", "Ice Cream Vanilla 1L",
                     "Frozen Fries 750g", "Frozen Molokhia 400g", "Frozen Fish Fillet 500g", "Frozen Pastry 10pc", "Frozen Spinach 400g", "Ice Cream Chocolate 1L"],
    "Baby & Infant": ["Baby Diapers M 30pc", "Baby Wipes 72pc", "Infant Formula 400g", "Baby Shampoo 200ml",
                      "Baby Cereal 250g", "Feeding Bottle 250ml", "Baby Oil 200ml", "Teething Gel 15g", "Baby Lotion 200ml", "Baby Powder 200g"],
}

SUPPLIERS = ["Delta Distribution Co.", "Nile Trading Group", "Cairo Wholesale Partners",
             "Egyptian Foods Supply", "Alexandria Import House", "Giza Retail Logistics",
             "Nile Delta Beverages", "Cairo Fresh Logistics"]

products = []          # (sku, name, category, unit_cost, lead_time, supplier)
sku_no = 0
for category, names in CATEGORIES.items():
    for name in names:
        for variant in range(1, 7):          # 10 categories x 10 names x 6 variants = 600
            if sku_no >= 600:
                break
            sku_no += 1
            sku = f"SKU{sku_no:04d}"
            display = name if variant == 1 else f"{name} {['Classic','Family','Value','Premium','Mini'][variant-2]}"
            cost = round(rng.uniform(6, 480), 2)
            lead = rng.choice([2, 3, 4, 5, 7, 7, 10, 14, 21])
            products.append((sku, display, category, cost, lead, rng.choice(SUPPLIERS)))
        if sku_no >= 600:
            break
    if sku_no >= 600:
        break
if len(products) != 600:
    raise SystemExit(f"expected 600 named products, built {len(products)}")

AS_OF = date(2026, 9, 30)
START = date(2026, 7, 1)
DAYS = (AS_OF - START).days + 1

# ---- stock: every SKU at BR01, a random subset elsewhere (5683 rows) ----
counts = [600] + [563, 566, 568, 570, 561, 567, 559, 564, 565]
counts[-1] += 5683 - sum(counts)
pairs = []
for (code, _), count in zip(WAREHOUSES, counts):
    chosen = products if count >= len(products) else rng.sample(products, count)
    for p in chosen:
        pairs.append((code, p))
pairs.sort(key=lambda x: (x[0], x[1][0]))

# ---- each pair gets a stocking story, so the dashboard has something to show ----
POLICIES = [("stockout", 3), ("critical", 10), ("watch", 18), ("healthy", 44), ("overstock", 16), ("slow", 6)]
weights = [w for _, w in POLICIES]
slow_pairs = set()
for code, p in pairs:
    policy = rng.choices([n for n, _ in POLICIES], weights=weights)[0]
    if policy == "slow":
        slow_pairs.add((code, p[0]))

# A slow pair is either dead stock (no sales at all in the window) or a sporadic seller: a handful
# of small invoices spread across the 92 days. Both belong in the slow-moving report; only the first
# is the "no sale" case.
slow_sorted = sorted(slow_pairs)
dead_pairs = {pair for pair in slow_sorted if rng.random() < 0.35}
sparse_pairs = [pair for pair in slow_sorted if pair not in dead_pairs]

# ---- sales: only for pairs that exist in stock and are not slow movers, 92 days ----
codes = [w[0] for w in WAREHOUSES]
by_code = {c: [p for p in pairs if p[0] == c and (p[0], p[1][0]) not in slow_pairs] for c in codes}
rows = []
doc_no = 0
for day_offset in range(DAYS):
    d = START + timedelta(days=day_offset)
    for code in codes:
        available = by_code[code]
        invoices = rng.randint(30, 52)
        for _ in range(invoices):
            doc_no += 1
            document = f"INV-{doc_no:06d}"
            lines = rng.choices([1, 2, 3, 4, 5, 6], weights=[18, 26, 24, 16, 10, 6])[0]
            picked = rng.sample(available, min(lines, len(available)))
            for line_no, (c, p) in enumerate(picked, start=1):
                qty = rng.choices([1, 2, 3, 4, 6, 8, 10, 12, 18, 24, 36], weights=[24, 20, 14, 10, 9, 7, 6, 4, 3, 2, 1])[0]
                gross = qty * p[3]
                discount = rng.choice([0, 0, 0, 0.02, 0.05, 0.10])
                rows.append([d.isoformat(), c, p[0], qty, f"{gross * (1 - discount):.2f}", document, line_no])

# the sporadic sellers: 1-4 small lines each, on random days
by_sku = {p[0]: p for p in products}
for code, sku in sparse_pairs:
    p = by_sku[sku]
    for _ in range(rng.randint(1, 4)):
        d = START + timedelta(days=rng.randrange(DAYS))
        qty = rng.randint(1, 4)
        doc_no += 1
        rows.append([d.isoformat(), code, sku, qty, f"{qty * p[3]:.2f}", f"INV-{doc_no:06d}", 1])

rows.sort(key=lambda r: (r[0], r[5], r[6]))

sold = {}
for r in rows:
    sold[(r[1], r[2])] = sold.get((r[1], r[2]), 0) + r[3]

# ---- snapshot: on-hand is a number of days of cover, chosen per policy ----
# Bands are a stated assumption about a typical distributor: most stock is healthy, roughly a fifth
# of pairs sits above target, and only a minority of those is severe. See DERIVATION.md.
COVER = {
    "stockout": (0, 0),
    "critical": (1, 9),
    "watch": (10, 29),
    "healthy": (30, 90),
    "overstock": (100, 250),
    "slow": (30, 200),
}
stock = []
for code, p in pairs:
    units = sold.get((code, p[0]), 0)
    avg_daily = units / DAYS
    policy = "slow" if (code, p[0]) in slow_pairs else None
    if policy is None:
        # recover the policy band from the cover we are about to draw: draw once, then label it
        band = rng.choices([n for n, _ in POLICIES if n != "slow"],
                           weights=[w for n, w in POLICIES if n != "slow"])[0]
    else:
        band = policy
    low, high = COVER[band]
    if band == "stockout":
        on_hand = 0
    elif band == "slow":
        on_hand = int(round(rng.uniform(low, high)))
    else:
        on_hand = int(round(max(0.0, avg_daily * rng.uniform(low, high))))
    min_stock = math.ceil(avg_daily * p[4]) if units else int(round(rng.uniform(0, 12)))
    on_order = ""
    if rng.random() < 0.05:
        on_order = int(round(max(1, avg_daily * p[4] * rng.uniform(0.5, 1.5))))
    stock.append([AS_OF.isoformat(), code, p[0], p[1], p[2], "piece", on_hand, on_order,
                  f"{p[3]:.2f}", min_stock, p[4], p[5]])

stock.sort(key=lambda r: (r[1], r[2]))

def write(name, header, data):
    with open(OUT / name, "w", newline="", encoding="utf-8") as f:
        w = csv.writer(f); w.writerow(header); w.writerows(data)
    print(f"{name}: {len(data)} rows, {(OUT / name).stat().st_size / 1e6:.2f} MB")

write("warehouses_to_create.csv", ["warehouse_code", "name"], [[c, n] for c, n in WAREHOUSES])
write("stock_2026-09-30.csv",
      ["as_of_date", "warehouse_code", "sku", "product_name", "category", "unit",
       "quantity_on_hand", "quantity_on_order", "unit_cost", "min_stock_qty", "lead_time_days", "supplier_name"],
      stock)
write("sales_2026-07-01_to_2026-09-30.csv",
      ["sale_date", "warehouse_code", "sku", "quantity", "net_amount", "document_number", "line_number"], rows)

print(f"SKUs {len(products)}  stock pairs {len(stock)}  sales lines {len(rows)}  invoices {doc_no}")
print(f"pairs with sales {len(sold)}  pairs with no sales {len(stock) - len(sold)}")
