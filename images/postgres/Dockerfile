# kalla/postgres: the stock pgvector image plus the PGDG pgbackrest package and its configuration, nothing else
# (plans/platform/repo-and-deployment.md §5.2, simplification pass §14). Build from the repository root:
#   docker build -f images/postgres/Dockerfile -t kalla/postgres:latest .
# Dockerfile.dockerignore next to this file limits the context to the one file copied below.
# postgresql.conf, pg_hba.conf, init.sql, certificates and the pgBackRest repository settings are mounted, not baked.

# pgBackRest 2.59.3 (upstream 2026-10-04, PGDG's trixie build of 2026-10-05, amd64), by checksum from PGDG's archive, which
# keeps old versions: the live repository lists only the newest three, so a pinned version leaves it and the build breaks.
# The checksum is the one in the archive's signed index (trixie-pgdg-archive). From 2.60 a page checksum error stops a
# restore and the expiry of backups by default, so moving to it is a change of its own.
FROM scratch AS pgbackrest
ADD --checksum=sha256:3ed9233fb041238cfb12207682f6183629be5e4623e4a4b7f48e8f14c9c02919 \
    https://apt-archive.postgresql.org/pub/repos/apt/pool/main/p/pgbackrest/pgbackrest_2.59.3-1.pgdg13+1_amd64.deb /pgbackrest.deb

# pgvector 1.0.0 on PostgreSQL 17 (Debian trixie; 17.12, built 2026-12-08); the same pin as the AppHost and TestKit.
FROM pgvector/pgvector:1.0.0-pg17-trixie@sha256:5b07d56d9dff59b4dcfa6bb385f1870c9c4a2f30389bab4444e8d361e0739061

# pgBackRest's dependencies come from the PGDG and Debian repositories the base image already configures. The package's
# /etc/pgbackrest.conf is replaced by the file below.
# Base packages with a High fix the base (built 2026-12-08) doesn't have yet, from the image scan (audit.yml): glibc
# 2.41-12+deb13u5, CVE-2026-136270 and -84243, fixed in trixie-security's deb13u6; shadow's login.defs and passwd
# 1:4.17.4-2, CVE-2026-150246, fixed in trixie-security's 1:4.17.5-0+deb13u1 (the scan of 0.14.1, #1594). Nothing else
# of the base is upgraded. Each line goes when a newer base has the fix.
RUN --mount=type=bind,from=pgbackrest,source=/pgbackrest.deb,target=/tmp/pgbackrest.deb \
    apt-get update \
    && apt-get install -y --no-install-recommends /tmp/pgbackrest.deb \
        libc6=2.41-12+deb13u6 libc-bin=2.41-12+deb13u6 libc-l10n=2.41-12+deb13u6 locales=2.41-12+deb13u6 \
        login.defs=1:4.17.5-0+deb13u1 passwd=1:4.17.5-0+deb13u1 \
    && rm -rf /var/lib/apt/lists/* /etc/pgbackrest.conf \
    && install -d -m 0755 /etc/pgbackrest /etc/pgbackrest/conf.d

COPY --chmod=0644 deploy/pgbackrest/pgbackrest.conf /etc/pgbackrest/pgbackrest.conf

USER 999:999

# Last on purpose: every RUN after an ARG sees it as an environment variable, so a new REVISION (each commit) would
# invalidate the cache of the layers above. Only the labels read these values.
ARG VERSION=dev
ARG REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/thekim1/kalla" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.revision="${REVISION}" \
      org.opencontainers.image.title="kalla/postgres"
