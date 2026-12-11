# kalla/renderer: Playwright's launch-server with Chromium, nothing else (repo-and-deployment §5.4, connectors design
# §8.3; checked in the A-9 spike, results-a row 29). The worker drives it over WebSocket and fetches every request the
# page makes itself; the container sits only on the internal render network. Contract and run options: README.md.
#   docker build -t kalla/renderer:dev images/renderer
# Test: images/renderer/test.sh.

# Playwright 1.65.1 on Ubuntu 24.04 (built 2026-11-13), the same exact version as the worker's Microsoft.Playwright
# NuGet. It ships the browsers and their system libraries but no Playwright package.
FROM mcr.microsoft.com/playwright:v1.65.1-noble@sha256:1507cbfc550a63a6b7396791ca4f00df17beb56342d2447b3f106c306f525579 AS build

WORKDIR /srv/renderer
# playwright-core from the lockfile (integrity-checked by npm ci), installed here so nothing is downloaded at start:
# `npx playwright` would fetch it from npm, and the render network has no route out.
COPY package.json package-lock.json ./
RUN npm ci --ignore-scripts --no-audit --no-fund && rm -rf /root/.npm /tmp/*
# The base's packages lag behind Ubuntu's security fixes (issue #818: apt, libc and others): upgraded from a dated
# snapshot of Ubuntu's archive in place of the base's ubuntu.sources. The live archive would make the step's result
# depend on the build date while its cache key does not: a release built from a cached layer ships whatever the archive
# held when the layer was first built (#1463). With a date the layer is the same content whether cached or not, and
# moving the date is the security update. Node, the renderer's only runtime, comes from the base's NodeSource source,
# which has no snapshot: it is pinned to an exact version instead (NODEJS_VERSION, an apt preference, checked after the
# upgrade), so the layer is just as fixed, and moving the pin is Node's update (26.15.0: Node's security release of
# 2026-12-07). 20261209T000000Z: the first daily snapshot with libc6 2.39-0ubuntu8.13 and dbus 1.14.10-4ubuntu4.2
# (noble-security, 2026-12-08), the High fixes from the image scan of 0.14.0; newer than 7 days, which the 7-day rule
# allows during development (Decisions table "7-day rule in development"). npm and yarn go afterwards: only node runs,
# and npm's bundled packages (undici, brace-expansion) carry their own advisories.
ARG UBUNTU_SNAPSHOT=20261209T000000Z
ARG NODEJS_VERSION=26.15.0-1nodesource1
RUN rm -f /etc/apt/sources.list.d/ubuntu.sources \
    && printf '%s\n' "Package: nodejs" "Pin: version ${NODEJS_VERSION}" "Pin-Priority: 1001" \
        > /etc/apt/preferences.d/nodejs \
    && printf '%s\n' \
        "Types: deb" \
        "URIs: https://snapshot.ubuntu.com/ubuntu/${UBUNTU_SNAPSHOT}" \
        "Suites: noble noble-updates noble-security" \
        "Components: main universe restricted multiverse" \
        "Signed-By: /usr/share/keyrings/ubuntu-archive-keyring.gpg" \
        > /etc/apt/sources.list.d/snapshot.sources \
    && apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get upgrade -y --no-install-recommends \
    && test "$(dpkg-query -W -f='${Version}' nodejs)" = "${NODEJS_VERSION}" \
    && apt-get clean && rm -rf /var/lib/apt/lists/* /var/log/apt /var/log/dpkg.log /tmp/* \
    && rm -rf /usr/lib/node_modules/npm /usr/lib/node_modules/yarn /usr/bin/npm /usr/bin/npx /usr/bin/yarn /usr/bin/yarnpkg
# Only Chromium's headless shell is launched (headless: true): Firefox, WebKit and full Chromium go (about 1 GB). The
# base leaves /ms-playwright world-writable; read-only for everyone but root here.
RUN rm -rf /ms-playwright/firefox-* /ms-playwright/webkit-* /ms-playwright/chromium-[0-9]* \
    && chmod -R go-w /ms-playwright
COPY --chmod=0644 launch-server.json ./
COPY --chmod=0755 start.sh ./

# One layer of the pruned file system: deleting in a RUN step would leave the browsers in the base's layers.
FROM scratch
COPY --from=build / /
ENV PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin \
    LANG=C.UTF-8 \
    LC_ALL=C.UTF-8 \
    PLAYWRIGHT_BROWSERS_PATH=/ms-playwright \
    HOME=/tmp
WORKDIR /srv/renderer
# No user of that id in the image: Chromium needs none, and HOME is the tmpfs. Compose runs it read-only with a tmpfs
# /tmp, no capabilities, no-new-privileges and images/renderer/seccomp.json (README.md).
USER 10002:10002
EXPOSE 3000
ENTRYPOINT ["/srv/renderer/start.sh"]

# The port answers, without the secret path: launch-server closes it when the browser exits, and then the process ends.
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=3 \
    CMD ["node", "-e", "require('net').connect(3000, '127.0.0.1').on('connect', () => process.exit(0)).on('error', () => process.exit(1))"]

# Last on purpose (see images/clamav/Dockerfile): only the labels read these values.
ARG VERSION=dev
ARG REVISION=unknown
LABEL org.opencontainers.image.source="https://github.com/thekim1/kalla" \
      org.opencontainers.image.version="${VERSION}" \
      org.opencontainers.image.revision="${REVISION}" \
      org.opencontainers.image.title="kalla/renderer"
