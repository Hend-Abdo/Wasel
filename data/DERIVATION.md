# Where the demo data comes from

The three files in this folder are generated, not collected from a real company. They are shaped to look like
a small Egyptian FMCG distributor so the dashboard has something realistic to calculate.

| File | Rows | What it is |
|---|---|---|
| `warehouses_to_create.csv` | 10 | The ten branches, by code and name. Administrators create warehouses (BR-11), so this is not an import. |
| `stock_2026-09-30.csv` | 5,683 | One stock snapshot: 600 SKUs across the ten branches, 2026-09-30. |
| `sales_2026-07-01_to_2026-09-30.csv` | 111,954 | 92 days of sales lines: 38,621 documents across the ten branches. |

`generate_demo_data.py` writes all three. It is seeded (`SEED = 20261212`), so running it again produces byte-identical
files, and it needs nothing but Python 3:

```bash
python3 data/generate_demo_data.py
```

## Why it is generated rather than downloaded

An earlier draft of this project used a public Kaggle retail dataset and derived the three files from it. Those
derived files were built in a throwaway environment and were never committed, so they no longer exist. Rather than
pretend the numbers in an older report are still available, this script generates an equivalent dataset with the
same shape (600 SKUs, 10 branches, one snapshot date, 92 days of sales) and the same column layout the importer
expects. The row counts therefore differ from that older report.

## How it is shaped

- **Products.** 600 SKUs in 10 categories (beverages, dry grocery, dairy, bakery, snacks, household, personal care,
  OTC health, frozen, baby). Every category carries ten real FMCG product names and each name has six pack variants
  (plain, Classic, Family, Value, Premium, Mini), so 10 x 10 x 6 fills all 600 SKUs with names a distributor would
  actually stock. There are no placeholder names like "General Item 598"; the generator fails rather than emit one.
  Each SKU has a fixed unit cost and a lead time between 2 and 21 days.
- **Branches.** Every SKU is stocked in BR01; the other nine branches carry a random 559-570 of the 600, which is why
  the snapshot has 5,683 rows rather than 6,000.
- **Sales.** Only at branches where the SKU is stocked. About 6% of product/branch pairs are slow movers, and they
  are split two ways so the slow-moving report is not a wall of zeros: roughly 65% of them are sporadic sellers with
  1-4 small sales lines spread across the 92 days, and the remaining 35% are dead stock with no sale at all in the
  window. That leaves 130 of the 5,683 pairs with no sale in the window, which is what a real branch network looks
  like; the rest of the slow movers carry a real last-sale date and a real (very long) days-of-cover figure.
- **Stock levels.** Each pair is given a stocking story: out of stock (3%), critical cover of 1-9 days (10%),
  watch at 10-29 days (18%), healthy at 30-90 days (44%), overstock at 100-250 days (16%), and the slow pairs
  (6%), which hold 30-200 units regardless of their sales rate. This is what makes the risk bands and the
  replenishment list non-trivial.

  These bands are a stated assumption about a typical distributor, not a measurement: most stock healthy, about a
  fifth of pairs above target, and only a minority of those severe. What the generator controls is the distribution
  of the sample data. The analysis rules, the thresholds and every calculation are unchanged, and each report is
  still computed from whatever the data says. Measured on the files as generated: 5,382 pairs hold stock, 1,201
  (22%) sit above 90 days of cover, and 205 of those (17% of the excess, 4% of all stocked pairs) are severe.
- **Minimum stock and lead time.** `min_stock_qty` is the reorder point: average daily units times the product's
  lead time, rounded up. `quantity_on_order` is filled on about 5% of rows.

Every figure the reports show is computed from these files by SQL. Nothing is adjusted to make a report read better:
if the data says a pair is slow, the report says so.

Nothing in this folder is real commercial data, and no figure produced from it should be used for a business
decision. It exists so the pipeline, the queries and the dashboard can be run and reviewed.
