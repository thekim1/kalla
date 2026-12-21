-- Brings the vector extension of an existing ragdb to the version the running image carries, as the Postgres superuser
-- (vector is not a trusted extension, so the DDL role can't). The one-shot kalla-roles runs it before every
-- kalla-migrate (Compose and the Portainer stack, deploy/compose.rag.yaml); rolling-update.sh --with-postgres and
-- deploy/kubernetes/deploy.sh run the statement themselves. On a database that has the version already it changes nothing.
--
-- The version comes from the server's files, not from this container's: where kalla-postgres still runs an earlier
-- image, "nothing to update" would be wrong. The two are therefore compared first (kalla-roles runs the image
-- kalla-postgres is meant to run), and a difference stops here, before the migrations.
\connect ragdb
-- Without the notice "version ... is already installed", which every run after the first would print.
SET client_min_messages = warning;
\set image_version `sed -n "s/^default_version = '\(.*\)'.*/\1/p" /usr/share/postgresql/*/extension/vector.control`
SELECT default_version AS server_version, default_version = :'image_version' AS same_image
FROM pg_available_extensions WHERE name = 'vector' \gset
\if :same_image
\else
\warn 'kalla-postgres runs an image with pgvector' :server_version 'and this container one with' :image_version
DO $$ BEGIN RAISE EXCEPTION 'the vector extension was not updated: recreate kalla-postgres from its new image, then run kalla-roles again'; END $$;
\endif
SELECT (SELECT extversion FROM pg_extension WHERE extname = 'vector') AS before \gset
ALTER EXTENSION vector UPDATE;
SELECT extversion AS after, extversion = :'before' AS unchanged FROM pg_extension WHERE extname = 'vector' \gset
\if :unchanged
\echo 'vector extension' :after 'is current'
\else
\echo 'updated the vector extension from' :before 'to' :after
\endif
