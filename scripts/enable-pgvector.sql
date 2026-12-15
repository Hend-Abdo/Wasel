-- Optional: let the database select the nearest document passages with pgvector.
--
-- Nothing in Wasel requires this. The migrations store every embedding as a plain double precision[]
-- array and the API compares them itself, which works on any PostgreSQL 16 with no extension at all.
-- The API checks for this setup at runtime and reports what it found on GET /api/documents
-- (vectorIndex.enabled). If the extension or this column is missing, nothing breaks: retrieval takes
-- the array path exactly as before.
--
-- Install the extension for your server first, for example:
--   Debian/Ubuntu:  sudo apt install postgresql-16-pgvector
--   Docker:         use the image pgvector/pgvector:pg16 instead of postgres:16
--   Windows:        the EDB installer does not ship it; see github.com/pgvector/pgvector for builds
--
-- Then run this file once, against the Wasel database:
--   psql -U postgres -d wasel -f scripts/enable-pgvector.sql
--
-- The column is vector(3072), the size of gemini-embedding-001. No index is created on purpose:
-- pgvector's HNSW index is limited to 2000 dimensions, so at 3072 the query uses an exact scan, which
-- is fast at this product's scale. If the corpus ever grows past a few hundred thousand passages, add
-- a halfvec(3072) column with an HNSW index instead; the API's contract does not change.
--
-- To undo, the API returns to the array path immediately:
--   ALTER TABLE "DocumentChunk" DROP COLUMN IF EXISTS "EmbeddingVector";
--   DROP EXTENSION IF EXISTS vector;

CREATE EXTENSION IF NOT EXISTS vector;

ALTER TABLE "DocumentChunk" ADD COLUMN IF NOT EXISTS "EmbeddingVector" vector(3072);
