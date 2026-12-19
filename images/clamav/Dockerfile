# kalla/clamav: the official ClamAV 1.4 LTS image plus our clamd.conf and freshclam.conf and the Debian fixes below
# (plans/platform/repo-and-deployment.md §5.5). The AppHost builds it from this directory; by hand:
#   docker build -t kalla/clamav:dev images/clamav
# Mount a volume on /var/lib/clamav: the first start downloads the signatures from database.clamav.net (no mirror),
# later starts reuse them, and freshclam updates them FRESHCLAM_CHECKS times a day. clamd answers on TCP 3310.
# Runs hardened (read-only root file system, tmpfs /tmp, no capabilities): it writes only to /tmp and the volume.
# Test: images/clamav/test.sh.

# ClamAV 1.4.7 on Debian 13, "_base": without bundled signatures, as ClamAV advises when they live in a volume. 1.4.7
# (released 2026-11-18) fixes CVE-2026-76411, -76414, -76415 and -76422, among others. The tag's build of 2026-12-07
# (Debian 13.8, with the openssl 3.5.10 and krb5 fixes), pinned on 2026-12-11: the 7-day rule does not apply during
# development (user, Decisions table "7-day rule in development").
FROM clamav/clamav-debian:1.4.7_base@sha256:c9168ec9245cae859134dc354bc67cbbdf9a7c891fbcb6efa9be52156b753c01

# Base packages with a High fix the pinned build (2026-12-07) doesn't have yet, from the image scan (audit.yml):
# glibc 2.41-12+deb13u5, CVE-2026-136270 and -84243, fixed in trixie-security's deb13u6; shadow's login.defs and
# passwd 1:4.17.4-2, CVE-2026-150246, fixed in trixie-security's 1:4.17.5-0+deb13u1 (the scan of 0.14.1, #1594; the
# tag's newer build of 2026-12-14 has neither fix, so the pin stays). Nothing else of the base is upgraded. The step
# goes when a rebuild of the tag has the fixes.
RUN apt-get update \
    && apt-get install -y --no-install-recommends --only-upgrade \
        libc6=2.41-12+deb13u6 libc-bin=2.41-12+deb13u6 login.defs=1:4.17.5-0+deb13u1 passwd=1:4.17.5-0+deb13u1 \
    && rm -rf /var/lib/apt/lists/*

COPY --chmod=0644 clamd.conf freshclam.conf /etc/clamav/

# Read by /init-unprivileged: freshclam checks for new signatures 4 times a day (§5.5).
ENV FRESHCLAM_CHECKS=4

# The image's clamav user (uid and gid 1000), with the image's entrypoint for running without root: it downloads the
# signatures if the volume has none, then starts freshclam and clamd in the foreground.
USER 1000:1000
ENTRYPOINT ["/init-unprivileged"]

# A real scan of a small clean file through clamd's socket, not `clamdscan --ping`: after a failed reload with
# ConcurrentDatabaseReload no, clamd 1.4 still answers PING but has no engine and every scan ends in ERROR. The
# timeout covers a reload, during which scans wait; the start period covers the first download into an empty volume.
HEALTHCHECK --interval=30s --timeout=30s --start-period=10m --retries=3 \
    CMD ["clamdscan", "--no-summary", "/etc/clamav/clamd.conf"]

# Last on purpose: every RUN after an ARG sees it as an environment variable, so a new REVISION (each commit) would
# invalidate the cache of the layers above. Only the labels read these values.
ARG VERSION=dev
ARG REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/thekim1/kalla" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.revision="${REVISION}" \
      org.opencontainers.image.title="kalla/clamav"
