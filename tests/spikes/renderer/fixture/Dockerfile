# Fixture sites for the renderer spike; the repo's pinned Python base (src/parser/Dockerfile).
FROM python:3.12.16-slim-trixie@sha256:5b5fe805d367f8f5a359ded6ab2652b7f9a206453ee6ee789c0045ba6ec15016
COPY server.py /srv/fixture/server.py
COPY www /srv/fixture/www
USER 10003:10003
ENTRYPOINT ["python", "-I", "/srv/fixture/server.py"]
