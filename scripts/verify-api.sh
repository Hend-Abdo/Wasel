#!/usr/bin/env bash
# End-to-end checks against a running Wasel API. Every check is a real HTTP call against PostgreSQL.
# Usage: scripts/verify-api.sh [base-url] [owner-email] [owner-password]
set -u
BASE="${1:-http://127.0.0.1:5000}"
EMAIL="${2:-owner@wasel.local}"
PASSWORD="${3:-WaselDemo!2026}"
# The demo CSVs are generated, not committed (data/*.csv is gitignored), so the two upload checks
# need a real file. Pass one as the fourth argument, or let the script skip them with a note.
STOCK_CSV="${4:-$(cd "$(dirname "$0")/.." && pwd)/data/stock_2026-09-30.csv}"
PASS=0; FAIL=0
ok()   { PASS=$((PASS+1)); printf '  ok   %s\n' "$1"; }
bad()  { FAIL=$((FAIL+1)); printf '  FAIL %s  (expected %s, got %s)\n' "$1" "$2" "$3"; }
check(){ if [ "$2" = "$3" ]; then ok "$1"; else bad "$1" "$2" "$3"; fi; }
code() { curl -s -o /tmp/vbody.json -w '%{http_code}' "$@"; }
jqv()  { jq -r "$1" /tmp/vbody.json 2>/dev/null; }

echo "== health and authentication =="
check "GET /api/health is 200" 200 "$(code "$BASE/api/health")"
check "health reports the database reachable" "true" "$(jqv .databaseReachable)"
check "GET /api/stock-health without a token is 401" 401 "$(code "$BASE/api/stock-health")"
check "POST /api/assistant/ask without a token is 401" 401 "$(code -X POST "$BASE/api/assistant/ask" -H 'Content-Type: application/json' -d '{"question":"hi"}')"

code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' \
  -d "{\"email\":\"$EMAIL\",\"password\":\"$PASSWORD\"}" >/dev/null
TOKEN=$(jqv .token)
if [ -n "$TOKEN" ] && [ "$TOKEN" != "null" ]; then ok "login returns a token"; else bad "login returns a token" "a token" "none"; fi
AUTH="Authorization: Bearer $TOKEN"
check "login reports the company" "Wasel Demo Distribution" "$(jqv .companyName)"
check "login reports the Owner role" "Owner" "$(jqv .user.role)"
check "wrong password is 401" 401 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$EMAIL\",\"password\":\"wrong-password-1\"}")"

check "GET /api/auth/me is 200" 200 "$(code "$BASE/api/auth/me" -H "$AUTH")"
check "me reports manageUsers for the owner" "true" "$(jqv .permissions.manageUsers)"

echo "== reports (real database figures) =="
check "GET /api/stock-health is 200" 200 "$(code "$BASE/api/stock-health" -H "$AUTH")"
check "stock health covers 10 warehouses" 10 "$(jqv '.warehouses | length')"
check "stock health has units on hand" "true" "$(jqv '(.warehouses | map(.unitsOnHand) | add) > 0')"
check "GET /api/stockout-risk is 200" 200 "$(code "$BASE/api/stockout-risk?take=200" -H "$AUTH")"
check "stockout risk bands out/critical" "true" "$(jqv '(.countsByRisk.out + .countsByRisk.critical) > 0')"
check "GET /api/replenishment is 200" 200 "$(code "$BASE/api/replenishment" -H "$AUTH")"
check "replenishment suggests lines" "true" "$(jqv '.itemsToOrder > 0')"
check "GET /api/slow-moving is 200" 200 "$(code "$BASE/api/slow-moving" -H "$AUTH")"
check "slow moving counts a no-sale band" "true" "$(jqv '.countsByStatus.no_sales >= 0')"
check "GET /api/excess-stock is 200" 200 "$(code "$BASE/api/excess-stock" -H "$AUTH")"
check "excess stock has pairs over target" "true" "$(jqv '.pairsOverTarget > 0')"

echo "== inventory =="
check "GET /api/products is 200" 200 "$(code "$BASE/api/products?pageSize=5" -H "$AUTH")"
check "product list is paged to 5" 5 "$(jqv '.items | length')"
check "product list totals 600 products" 600 "$(jqv '.productsInCompany')"
check "search narrows the list" "true" "$(code "$BASE/api/products?search=rice" -H "$AUTH" >/dev/null; jqv '.total < 600 and .total > 0')"
PID=$(code "$BASE/api/products?search=rice" -H "$AUTH" >/dev/null; jqv '.items[0].productId')
check "GET /api/products/{id} is 200" 200 "$(code "$BASE/api/products/$PID" -H "$AUTH")"
check "product detail breaks down by warehouse" "true" "$(jqv '(.warehouses | length) > 0')"
check "GET /api/warehouses is 200" 200 "$(code "$BASE/api/warehouses" -H "$AUTH")"
check "warehouse list still has the 10 seeded branches" "true" "$(jqv '[.warehouses[] | select(.isActive)] | length >= 10')"

echo "== exports =="
for e in stock-health replenishment stockout-risk slow-moving excess-stock; do
  s=$(curl -s -o /tmp/vcsv -w '%{http_code}' "$BASE/api/$e/export" -H "$AUTH")
  n=$(wc -c < /tmp/vcsv)
  if [ "$s" = "200" ] && [ "$n" -gt 500 ]; then ok "export $e is a CSV of $n bytes"; else bad "export $e" "200 and >500 bytes" "$s / $n"; fi
done

echo "== import integrity =="
check "GET /api/imports is 200" 200 "$(code "$BASE/api/imports" -H "$AUTH")"
BATCH=$(jqv '.[0].importBatchId')
check "import history is not empty" "true" "$([ -n "$BATCH" ] && [ "$BATCH" != "null" ] && echo true || echo false)"
check "GET /api/imports/{id} is 200" 200 "$(code "$BASE/api/imports/$BATCH" -H "$AUTH")"
if [ ! -r "$STOCK_CSV" ]; then
  echo "  skip duplicate-import check: no CSV at $STOCK_CSV (run data/generate_demo_data.py or pass one as the 4th argument)"
else
DUP=$(curl -s -o /tmp/vdup.json -w '%{http_code}' -X POST "$BASE/api/imports?type=stock" -H "$AUTH" -F "file=@$STOCK_CSV")
check "re-importing the same file is refused" 409 "$DUP"
check "the refusal names the fingerprint rule" "FILE_ALREADY_IMPORTED" "$(jq -r '.report.issuesByCode[] | select(.code=="FILE_ALREADY_IMPORTED") | .code' /tmp/vdup.json)"
fi

echo "== roles =="
STAMP=$(date +%s)
SUP="supervisor$STAMP@wasel.local"
check "owner can create a Sales Supervisor" 200 "$(code -X POST "$BASE/api/auth/users" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"email\":\"$SUP\",\"displayName\":\"Sales Supervisor\",\"password\":\"Supervisor!2026\",\"role\":\"SalesSupervisor\"}")"
code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$SUP\",\"password\":\"Supervisor!2026\"}" >/dev/null
SUPTOKEN=$(jqv .token); SUPAUTH="Authorization: Bearer $SUPTOKEN"
check "supervisor can read reports" 200 "$(code "$BASE/api/stock-health" -H "$SUPAUTH")"
if [ -r "$STOCK_CSV" ]; then
  check "supervisor cannot upload a file" 403 "$(code -X POST "$BASE/api/imports/preview?type=stock" -H "$SUPAUTH" -F "file=@$STOCK_CSV")"
fi
check "supervisor cannot create users" 403 "$(code -X POST "$BASE/api/auth/users" -H "$SUPAUTH" -H 'Content-Type: application/json' -d "{\"email\":\"x$STAMP@wasel.local\",\"displayName\":\"X\",\"password\":\"Another!2026\",\"role\":\"Owner\"}")"


echo "== catalogue management =="
STAMP2=$(date +%s)
NEW_SKU="SKU$STAMP2"
check "owner can create a product" 201 "$(code -X POST "$BASE/api/products" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"sku\":\"$NEW_SKU\",\"name\":\"Verification Product\",\"category\":\"Test\",\"unitOfMeasure\":\"piece\",\"leadTimeDays\":9}")"
NEW_PID=$(jqv .productId)
check "the new product appears in search" "true" "$(code "$BASE/api/products?search=$NEW_SKU" -H "$AUTH" >/dev/null; jqv '.total == 1')"
check "a duplicate SKU is refused" 409 "$(code -X POST "$BASE/api/products" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"sku\":\"$NEW_SKU\",\"name\":\"Duplicate\",\"unitOfMeasure\":\"piece\"}")"
check "the product can be edited" 200 "$(code -X PUT "$BASE/api/products/$NEW_PID" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"sku\":\"$NEW_SKU\",\"name\":\"Verification Product renamed\",\"unitOfMeasure\":\"pack\",\"leadTimeDays\":5}")"
check "an impossible lead time is rejected" 400 "$(code -X PUT "$BASE/api/products/$NEW_PID" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"sku\":\"$NEW_SKU\",\"name\":\"x\",\"leadTimeDays\":900}")"
# A fixed code, so repeated runs leave one extra inactive branch rather than one per run.
NEW_CODE="ZZTEST"
CREATE=$(code -X POST "$BASE/api/warehouses" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"code\":\"$NEW_CODE\",\"name\":\"Verification Warehouse\"}")
check "owner can create a warehouse (or it already exists)" "true" "$([ "$CREATE" = "201" ] || [ "$CREATE" = "409" ] && echo true || echo "$CREATE")"
if [ "$CREATE" = "201" ]; then NEW_WID=$(jqv .warehouseId); else code "$BASE/api/warehouses" -H "$AUTH" >/dev/null; NEW_WID=$(jqv ".warehouses[] | select(.code==\"$NEW_CODE\") | .warehouseId"); fi
check "a duplicate warehouse code is refused" 409 "$(code -X POST "$BASE/api/warehouses" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"code\":\"$NEW_CODE\",\"name\":\"Duplicate\"}")"
check "the warehouse can be edited" 200 "$(code -X PUT "$BASE/api/warehouses/$NEW_WID" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"code\":\"$NEW_CODE\",\"name\":\"Verification Warehouse renamed\",\"isActive\":false}")"
if [ -n "${SUPAUTH:-}" ]; then
  check "a sales supervisor cannot create a product" 403 "$(code -X POST "$BASE/api/products" -H "$SUPAUTH" -H 'Content-Type: application/json' -d "{\"sku\":\"${NEW_SKU}X\",\"name\":\"Nope\",\"unitOfMeasure\":\"piece\"}")"
  check "a sales supervisor cannot create a warehouse" 403 "$(code -X POST "$BASE/api/warehouses" -H "$SUPAUTH" -H 'Content-Type: application/json' -d "{\"code\":\"${NEW_CODE}X\",\"name\":\"Nope\"}")"
fi
check "the test product can be deactivated" 200 "$(code -X POST "$BASE/api/products/$NEW_PID/deactivate" -H "$AUTH")"
echo "  note: this leaves one inactive product ($NEW_SKU) and one inactive branch ($NEW_CODE) behind, both hidden from the product list"


echo "== password reset =="
if [ -n "${SUP:-}" ] && [ -n "${SUPTOKEN:-}" ]; then
  SUPID=$(code "$BASE/api/auth/users" -H "$AUTH" >/dev/null; jqv ".users[] | select(.email==\"$SUP\") | .userId")
  check "the owner can issue a one-time code" 200 "$(code -X POST "$BASE/api/auth/users/$SUPID/reset-code" -H "$AUTH")"
  RCODE=$(jqv .code)
  check "a wrong code is refused" 400 "$(code -X POST "$BASE/api/auth/reset-password" -H 'Content-Type: application/json' -d "{\"email\":\"$SUP\",\"code\":\"AAAA-AAAA-AA\",\"newPassword\":\"ResetPass!2026\"}")"
  check "a weak new password is refused" 400 "$(code -X POST "$BASE/api/auth/reset-password" -H 'Content-Type: application/json' -d "{\"email\":\"$SUP\",\"code\":\"$RCODE\",\"newPassword\":\"short\"}")"
  check "the issued code sets a new password" 200 "$(code -X POST "$BASE/api/auth/reset-password" -H 'Content-Type: application/json' -d "{\"email\":\"$SUP\",\"code\":\"$RCODE\",\"newPassword\":\"ResetPass!2026\"}")"
  check "the new password signs in" 200 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$SUP\",\"password\":\"ResetPass!2026\"}")"
  check "the same code cannot be used twice" 400 "$(code -X POST "$BASE/api/auth/reset-password" -H 'Content-Type: application/json' -d "{\"email\":\"$SUP\",\"code\":\"$RCODE\",\"newPassword\":\"AnotherPass!2026\"}")"
  NEWTOKEN=$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$SUP\",\"password\":\"ResetPass!2026\"}" >/dev/null; jqv .token)
  check "a signed-in person can change their own password" 200 "$(code -X POST "$BASE/api/auth/change-password" -H "Authorization: Bearer $NEWTOKEN" -H 'Content-Type: application/json' -d '{"currentPassword":"ResetPass!2026","newPassword":"AnotherPass!2026"}')"
  check "the changed password signs in" 200 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$SUP\",\"password\":\"AnotherPass!2026\"}")"
  check "a sales supervisor cannot issue a code" 403 "$(code -X POST "$BASE/api/auth/users/$SUPID/reset-code" -H "$SUPAUTH")"
fi


echo "== team management =="
NEWMAIL="member-$STAMP@wasel.local"
check "the owner can add a member" 200 "$(code -X POST "$BASE/api/auth/users" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"email\":\"$NEWMAIL\",\"displayName\":\"Team Test\",\"password\":\"MemberPass!2026\",\"role\":\"SalesSupervisor\"}")"
NEWID=$(jqv .userId)
check "the new member can sign in" 200 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$NEWMAIL\",\"password\":\"MemberPass!2026\"}")"
check "the same email cannot be added twice" 409 "$(code -X POST "$BASE/api/auth/users" -H "$AUTH" -H 'Content-Type: application/json' -d "{\"email\":\"$NEWMAIL\",\"displayName\":\"Team Test\",\"password\":\"MemberPass!2026\",\"role\":\"SalesSupervisor\"}")"
check "a sales supervisor cannot list members" 403 "$(code "$BASE/api/auth/users" -H "$SUPAUTH")"
check "a sales supervisor cannot add a member" 403 "$(code -X POST "$BASE/api/auth/users" -H "$SUPAUTH" -H 'Content-Type: application/json' -d "{\"email\":\"nope-$STAMP@wasel.local\",\"displayName\":\"No\",\"password\":\"MemberPass!2026\",\"role\":\"Owner\"}")"
check "the owner can deactivate a member" 200 "$(code -X POST "$BASE/api/auth/users/$NEWID/deactivate" -H "$AUTH")"
check "a deactivated member cannot sign in" 403 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$NEWMAIL\",\"password\":\"MemberPass!2026\"}")"
check "the owner can reactivate a member" 200 "$(code -X POST "$BASE/api/auth/users/$NEWID/activate" -H "$AUTH")"
check "the reactivated member can sign in" 200 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$NEWMAIL\",\"password\":\"MemberPass!2026\"}")"
check "the owner can change a member's role" 200 "$(code -X POST "$BASE/api/auth/users/$NEWID/role" -H "$AUTH" -H 'Content-Type: application/json' -d '{"role":"WarehouseManager"}')"
check "the new role is listed" "WarehouseManager" "$(code "$BASE/api/auth/users" -H "$AUTH" >/dev/null; jqv ".users[] | select(.userId==$NEWID) | .role")"
MEID=$(code "$BASE/api/auth/me" -H "$AUTH" >/dev/null; jqv .user.userId)
check "the owner cannot change their own role" 400 "$(code -X POST "$BASE/api/auth/users/$MEID/role" -H "$AUTH" -H 'Content-Type: application/json' -d '{"role":"SalesSupervisor"}')"
check "the import account cannot be deactivated" 400 "$(code -X POST "$BASE/api/auth/users/$(code "$BASE/api/auth/users" -H "$AUTH" >/dev/null; jqv '.users[] | select(.email=="system@wasel.local") | .userId')/deactivate" -H "$AUTH")"
check "reactivating hands back a one-time code" "true" "$(code -X POST "$BASE/api/auth/users/$NEWID/activate" -H "$AUTH" >/dev/null; jqv '.code != null')"
check "the owner can remove a test member" 200 "$(code -X DELETE "$BASE/api/auth/users/$NEWID" -H "$AUTH")"
check "a removed member cannot sign in" 403 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$NEWMAIL\",\"password\":\"MemberPass!2026\"}")"


echo "== audit log =="
check "the owner can read the audit log" 200 "$(code "$BASE/api/audit?take=20" -H "$AUTH")"
check "the log lists known actions" "true" "$(code "$BASE/api/audit" -H "$AUTH" >/dev/null; jqv '[.actions[] | select(.=="password.reset.issued")] | length > 0')"
check "the log can be filtered by action" "true" "$(code "$BASE/api/audit?eventType=password.reset.issued" -H "$AUTH" >/dev/null; jqv '[.entries[].eventType] | unique == ["password.reset.issued"]')"
check "a sales supervisor cannot read the audit log" 403 "$(code "$BASE/api/audit" -H "$SUPAUTH")"
check "the log pages: first page is capped at the page size" "true" "$(code "$BASE/api/audit?take=5&skip=0" -H "$AUTH" >/dev/null; jqv '.entries | length <= 5')"
check "the log reports a total for the filter" "true" "$(code "$BASE/api/audit?take=5&skip=0" -H "$AUTH" >/dev/null; jqv '.total >= (.entries | length)')"
check "the second page continues where the first ended" "true" "$(code "$BASE/api/audit?take=5&skip=0" -H "$AUTH" >/dev/null; FIRST=$(jqv '.entries[0].auditLogId'); code "$BASE/api/audit?take=5&skip=5" -H "$AUTH" >/dev/null; SECOND=$(jqv '.entries[0].auditLogId'); [ "$FIRST" != "$SECOND" ] && echo true || echo false)"
check "paging keeps working alongside a filter" "true" "$(code "$BASE/api/audit?eventType=product.created&take=2&skip=0" -H "$AUTH" >/dev/null; jqv '(.entries | length <= 2) and (.total >= 0)')"
check "an offset past the end returns an empty page, not an error" "0" "$(code "$BASE/api/audit?take=5&skip=100000" -H "$AUTH" >/dev/null; jqv '.entries | length')"
check "an empty log still answers" "true" "$(code "$BASE/api/audit?take=5" -H "$AUTH" >/dev/null; jqv '.total >= 0')"

echo "== tenant isolation =="
OTHER="tenant$STAMP@other.example"
code -X POST "$BASE/api/auth/register" -H 'Content-Type: application/json' \
  -d "{\"companyName\":\"Other Company $STAMP\",\"email\":\"$OTHER\",\"displayName\":\"Other Owner\",\"password\":\"OtherCompany!2026\"}" >/dev/null
OTOKEN=$(jqv .token); OAUTH="Authorization: Bearer $OTOKEN"
check "second company registers" "true" "$([ -n "$OTOKEN" ] && [ "$OTOKEN" != "null" ] && echo true || echo false)"
check "second company sees its own stock health with no rows" 0 "$(code "$BASE/api/stock-health" -H "$OAUTH" >/dev/null; jqv '.warehouses | length')"
check "second company sees no products" 0 "$(code "$BASE/api/products" -H "$OAUTH" >/dev/null; jqv '.total')"
check "second company cannot read the first company's product" 404 "$(code "$BASE/api/products/$PID" -H "$OAUTH")"
check "second company sees no imports" 0 "$(code "$BASE/api/imports" -H "$OAUTH" >/dev/null; jqv 'length')"
check "second company cannot read the first company's import batch" 404 "$(code "$BASE/api/imports/$BATCH" -H "$OAUTH")"
check "second company's excess report is empty" 0 "$(code "$BASE/api/excess-stock" -H "$OAUTH" >/dev/null; jqv '.pairsOverTarget')"



echo "== documents and the assistant's document tool =="
check "the document list answers with no documents" 200 "$(code "$BASE/api/documents" -H "$AUTH")"
check "the embedding model is the expected one" "gemini-embedding-001" "$(code "$BASE/api/documents" -H "$AUTH" >/dev/null; jqv .embeddingModel)"
check "and reports 3072 dimensions" "3072" "$(code "$BASE/api/documents" -H "$AUTH" >/dev/null; jqv .embeddingDimensions)"
BEFORE=$(code "$BASE/api/documents" -H "$AUTH" >/dev/null; jqv .count)
EMPTY_ANSWER=$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d '{"question":"What does the supply contract say about penalties?"}' >/dev/null; jqv .tool)
if [ "$BEFORE" = "0" ]; then
  check "a document question with no documents routes to the document tool" "search_documents" "$EMPTY_ANSWER"
  check "and says there is nothing to quote" "true" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d '{"question":"What does the supply contract say about penalties?"}' >/dev/null; jqv '.answer | test("No documents have been uploaded"; "i")')"
fi
DOCFILE="/tmp/wasel-doc-$STAMP.txt"
printf 'Verification price list. Rice 5kg costs 320 EGP per case. Lead time 7 days.\n' > "$DOCFILE"
check "a text document uploads" 200 "$(code -X POST "$BASE/api/documents" -H "$AUTH" -F "file=@$DOCFILE;type=text/plain" -F "sample=true")"
DOCID=$(jqv .documentId)
check "the assistant quotes it with the file name" "true" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d '{"question":"What does the price list say about rice?"}' >/dev/null; jqv '.answer | test("wasel-doc-"; "i")')"
check "and cites a page" "true" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d '{"question":"What does the price list say about rice?"}' >/dev/null; jqv '.answer | test("page 1"; "i")')"
check "an inventory question still answers from SQL" "stock_health" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d '{"question":"How many units do we have on hand?"}' >/dev/null; jqv .tool)"
check "a PDF that cannot be parsed is refused" 400 "$(printf '%%PDF-1.4 not really' > /tmp/wasel-bad-$STAMP.pdf; code -X POST "$BASE/api/documents" -H "$AUTH" -F "file=@/tmp/wasel-bad-$STAMP.pdf;type=application/pdf")"
check "the test document is removed" 200 "$(code -X DELETE "$BASE/api/documents/$DOCID" -H "$AUTH")"
check "the list is back to where it started" "$BEFORE" "$(code "$BASE/api/documents" -H "$AUTH" >/dev/null; jqv .count)"
rm -f "$DOCFILE" "/tmp/wasel-bad-$STAMP.pdf"

echo "== the optional vector index stays out of the way when it is not installed =="
# On a plain PostgreSQL this must be false. Set WASEL_EXPECT_VECTOR=true when running against a
# database where scripts/enable-pgvector.sql has been applied, to assert the other state.
VECTOR_EXPECT="${WASEL_EXPECT_VECTOR:-false}"
check "the document list reports the vector index state honestly" "$VECTOR_EXPECT" "$(code "$BASE/api/documents" -H "$AUTH" >/dev/null; jqv '.vectorIndex.enabled')"
check "and says why in plain words" "true" "$(code "$BASE/api/documents" -H "$AUTH" >/dev/null; jqv '.vectorIndex.detail | length > 10')"

echo "== Arabic document questions (keyword path, no model key) =="
ARFILE="/tmp/wasel-ar-$STAMP.txt"
printf '%s\n' \
  'قائمة أسعار المورد: الأرز ٥ كيلو بسعر ٣٢٠ جنيه للكرتونة. مدة التوريد سبعة أيام.' \
  'الغرامة على التأخير: ٢٥٠٠ جنيه عن كل أسبوع تأخير في التوريد.' > "$ARFILE"
check "an Arabic document uploads" 200 "$(code -X POST "$BASE/api/documents" -H "$AUTH" -F "file=@$ARFILE;type=text/plain" -F "sample=true")"
ARDOC=$(jqv .documentId)
ARQ='{"question":"كام غرامة التاخير في التوريد؟"}'
check "an Arabic question reaches the document tool" "search_documents" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d "$ARQ" >/dev/null; jqv .tool)"
check "and is answered from the Arabic document" "true" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d "$ARQ" >/dev/null; jqv '.answer | test("wasel-ar-"; "i")')"
check "the penalty page is quoted, not the price page" "true" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d "$ARQ" >/dev/null; jqv '.answer | test("غرامة"; "i")')"
check "a question written with a bare alef still finds the hamza spelling" "true" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d '{"question":"سعر الارز في قائمة الاسعار؟"}' >/dev/null; jqv '.answer | test("wasel-ar-"; "i")')"
check "a question no document answers says so instead of guessing" "true" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d '{"question":"ايه شروط استيراد المانجو المجفف من الفلبين؟"}' >/dev/null; jqv '.answer | test("No passage"; "i")')"
check "an Arabic inventory question still answers from SQL" "stock_health" "$(code -X POST "$BASE/api/assistant/ask" -H "$AUTH" -H 'Content-Type: application/json' -d '{"question":"ايه قيمة المخزون؟"}' >/dev/null; jqv .tool)"
check "the Arabic document is removed" 200 "$(code -X DELETE "$BASE/api/documents/$ARDOC" -H "$AUTH")"
rm -f "$ARFILE"

echo "== rate limiting (runs last: it locks this address out) =="
THROTTLE="throttle-$STAMP@wasel.local"
code -X POST "$BASE/api/auth/users" -H "$AUTH" -H 'Content-Type: application/json' \
  -d "{\"email\":\"$THROTTLE\",\"displayName\":\"Throttle Test\",\"password\":\"Throttle!2026\",\"role\":\"SalesSupervisor\"}" >/dev/null
TID=$(jqv .userId)
WRONG=0
for i in 1 2 3 4 5 6 7; do
  WRONG=$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$THROTTLE\",\"password\":\"WrongPass!$i\"}")
done
check "a burst of wrong passwords is locked out" 423 "$WRONG"
check "the locked account refuses the right password too" 423 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$THROTTLE\",\"password\":\"Throttle!2026\"}")"
check "another account is unaffected by that lockout" 200 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"owner@wasel.local\",\"password\":\"$PASSWORD\"}")"
check "the lockout is recorded in the audit log" "true" "$(code "$BASE/api/audit?eventType=auth.lockout" -H "$AUTH" >/dev/null; jqv '.count > 0')"
# keep pushing until the address itself is stopped
ADDR=0
for i in 1 2 3 4 5 6 7 8 9 10 11 12; do
  ADDR=$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"nobody-$i@wasel.local\",\"password\":\"WrongPass!$i\"}")
  [ "$ADDR" = "429" ] && break
done
check "a burst across many accounts is throttled by address" 429 "$ADDR"
if [ -n "${WASEL_LOCKOUT_WAIT_SECONDS:-}" ]; then
  echo "   waiting ${WASEL_LOCKOUT_WAIT_SECONDS}s for the lockout to expire"
  sleep "$WASEL_LOCKOUT_WAIT_SECONDS"
  check "the right password works once the lockout expires" 200 "$(code -X POST "$BASE/api/auth/login" -H 'Content-Type: application/json' -d "{\"email\":\"$THROTTLE\",\"password\":\"Throttle!2026\"}")"
fi

# The people this run created are removed again, so repeated runs do not pile up team members.
if [ -n "${TID:-}" ] && [ -n "${AUTH:-}" ]; then
  code -X DELETE "$BASE/api/auth/users/$TID" -H "$AUTH" >/dev/null 2>&1 || true
fi
if [ -n "${SUPID:-}" ] && [ -n "${AUTH:-}" ]; then
  code -X DELETE "$BASE/api/auth/users/$SUPID" -H "$AUTH" >/dev/null 2>&1 || true
fi

echo
echo "passed $PASS, failed $FAIL"
[ "$FAIL" -eq 0 ]
