-- Brings the vector extension of an existing ragdb to the version the running image carries, as the Postgres superuser
-- (vector is not a trusted extension, so the DDL role can't). The one-shot kalla-roles runs it before every
-- kalla-migrate (Compose and the Portainer stack, deploy/compose.rag.yaml); rolling-update.sh --with-postgres and
-- deploy/kubernetes/deploy.sh run the statement themselves. On a database that has the version already it changes nothing.
--
-- The version comes from the server's files, not from this container's: where kalla-postgres still runs an earlier
-- image, "is current" would be wrong. The two are therefore compared first (kalla-roles runs the image kalla-postgres
-- is meant to run), and a difference stops here, before the migrations.
--
-- A database whose extension is newer than the server's (a rollback to an earlier image) is left as it is, with a
-- warning: there is no way back for an extension, and stopping would keep the services down.
\connect ragdb
-- Without the notice "version ... is already installed", which every run after the first would print.
SET client_min_messages = warning;
\set image_version `sed -n "s/^default_version = '\(.*\)'.*/\1/p" /usr/share/postgresql/*/extension/vector.control`
SELECT :'image_version' <> '' AS image_known \gset
\if :image_known
\else
DO $$ BEGIN RAISE EXCEPTION 'the vector extension was not updated: this container has no /usr/share/postgresql/*/extension/vector.control to read its pgvector version from; kalla-roles needs the kalla/postgres image or one with the same layout'; END $$;
\endif
SELECT default_version AS server_version, default_version = :'image_version' AS same_image
FROM pg_available_extensions WHERE name = 'vector' \gset
\if :same_image
\else
\warn 'kalla-postgres runs an image with pgvector' :server_version 'and this container one with' :image_version
DO $$ BEGIN RAISE EXCEPTION 'the vector extension was not updated: recreate kalla-postgres from its new image, then run kalla-roles again'; END $$;
\endif
-- '' without the extension: ALTER EXTENSION then says that it does not exist. The versions are compared number by number.
SELECT before, before IN ('', :'server_version') OR (before ~ '^\d{1,9}(\.\d{1,9})*$' AND :'server_version' ~ '^\d{1,9}(\.\d{1,9})*$') AS comparable
FROM (SELECT coalesce((SELECT extversion FROM pg_extension WHERE extname = 'vector'), '') AS before) v \gset
\if :comparable
\else
\warn 'ragdb has the vector extension' :before 'and this database server offers' :server_version
DO $$ BEGIN RAISE EXCEPTION 'the vector extension was not updated: a version that is not numbers and dots can''t be compared; update the extension by hand, then run kalla-roles again'; END $$;
\endif
SELECT CASE WHEN :'before' IN ('', :'server_version') THEN false
            ELSE string_to_array(:'before', '.')::int[] > string_to_array(:'server_version', '.')::int[] END AS newer \gset
\if :newer
\warn 'warning: the vector extension was not updated: ragdb has' :before 'and this database server offers the earlier' :server_version '(a rollback); left as it is'
\else
ALTER EXTENSION vector UPDATE;
SELECT extversion AS after, extversion = :'before' AS unchanged FROM pg_extension WHERE extname = 'vector' \gset
\if :unchanged
\echo 'vector extension' :after 'is current'
\else
\echo 'updated the vector extension from' :before 'to' :after
\endif
\endif
