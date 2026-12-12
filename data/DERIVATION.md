# Where the demo data comes from

The three files in this folder are generated, not collected from a real company. They are shaped to look like
a small Egyptian FMCG distributor so the dashboard has something realistic to calculate.

| File | Rows | What it is |
|---|---|---|
| `warehouses_to_create.csv` | 10 | The ten branches, by code and name. Administrators create warehouses (BR-11), so this is not an import. |
| `stock_2026-09-30.csv` | 5,683 | One stock snapshot: 600 SKUs across the ten branches, 2026-09-30. |
| `sales_2026-07-01_to_2026-09-30.csv` | 109,825 | 92 days of sales lines: 37,675 documents across the ten branches. |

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
  OTC health, frozen, baby). Each has a fixed unit cost and a lead time between 2 and 21 days.
- **Branches.** Every SKU is stocked in BR01; the other nine branches carry a random 559-570 of the 600, which is why
  the snapshot has 5,683 rows rather than 6,000.
- **Sales.** Only at branches where the SKU is stocked. About 12% of product/branch pairs are deliberately quiet
  (no sale in the whole window) so the slow-mover path has data.
- **Stock levels.** Each pair is given a stocking story: out of stock (3%), critical cover of 1-9 days (10%),
  watch at 10-29 days (18%), healthy at 30-90 days (44%), overstock at 130-420 days (13%), and the quiet pairs
  (12%). This is what makes the risk bands and the replenishment list non-trivial.
- **Minimum stock and lead time.** `min_stock_qty` is the reorder point: average daily units times the product's
  lead time, rounded up. `quantity_on_order` is filled on about 5% of rows.

Nothing in this folder is real commercial data, and no figure produced from it should be used for a business
decision. It exists so the pipeline, the queries and the dashboard can be run and reviewed.
