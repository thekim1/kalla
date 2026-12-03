#!/usr/bin/env python3
"""The handbook's evaluation (admin design §19.5, to-verify #193; M-24): recall@5 of questions.jsonl on the built-in
handbook knowledge base, with the platform's own retrieval evaluation, as a release check run before the tag
(user, 2026-12-02).

    python3 -I scripts/evaluation/handbook/run.py (--container NAME | --deploy-env FILE) --out DIR
                                                  [--threshold 0.80] [--timeout 1800] [--questions FILE]

Runs against a stack whose handbook knowledge base is synced and live, embedding through a real gateway (a FakeGateway
stack runs, but its vectors mean nothing). Reaches Postgres the way scripts/evaluation/nightly.sh does, as its
superuser: --container NAME execs psql in a local postgres container (the development stack), --deploy-env FILE runs
`docker compose --env-file FILE exec postgres` (a Compose deployment).

1. Maps each question's page (a bundle path) to the handbook document of that upload, and its `also` pages too.
2. Replaces the handbook evaluation set's questions that this script wrote (CreatedBy below) with the file's, as
   `human` questions whose expected documents are those pages. The admin API refuses writes to the handbook
   (collection_built_in); this script is, like the sync, a writer of its own.
3. Enqueues an on-demand evaluation (variant hybrid) of the handbook, waits for its run and reads every question's
   rank of the first expected document in the top k (10).
4. Writes DIR/report.md and DIR/results.json: recall@5 overall, by language and by kind, and the misses. Exits 1 when
   recall@5 is under --threshold, 2 when the run could not happen.

Recall is by page (the platform's evaluation counts documents); each question's section is kept in the set for a later
section-level measure and for M-25. Nothing of a question is logged: the report is the only output.
"""

from __future__ import annotations

import argparse
import json
import subprocess
import sys
import time
from collections import defaultdict
from pathlib import Path

CREATED_BY = "scripts/evaluation/handbook"
HERE = Path(__file__).resolve().parent


def parse_args() -> argparse.Namespace:
    p = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    target = p.add_mutually_exclusive_group(required=True)
    target.add_argument("--container", help="a local postgres container (the development stack)")
    target.add_argument("--deploy-env", help="a Compose deployment's env file")
    p.add_argument("--out", required=True, type=Path)
    p.add_argument("--threshold", type=float, default=None, help="fail under this recall@5 (0..1)")
    p.add_argument("--timeout", type=int, default=1800)
    p.add_argument("--questions", type=Path, default=HERE / "questions.jsonl")
    return p.parse_args()


class Db:
    def __init__(self, args: argparse.Namespace) -> None:
        if args.container:
            self.cmd = ["docker", "exec", "-i", args.container, "sh", "-c",
                        'PGPASSWORD="$POSTGRES_PASSWORD" psql -h localhost -U postgres -d ragdb -X -q -A -t -v ON_ERROR_STOP=1']
        else:
            self.cmd = ["docker", "compose", "--env-file", args.deploy_env, "exec", "-T", "postgres",
                        "psql", "-U", "postgres", "-d", "ragdb", "-X", "-q", "-A", "-t", "-v", "ON_ERROR_STOP=1"]

    def run(self, sql: str) -> list[str]:
        done = subprocess.run(self.cmd, input=sql, capture_output=True, text=True, check=False)
        if done.returncode != 0:
            sys.exit(f"psql failed (exit {done.returncode}): {done.stderr.strip()}")
        return [line for line in done.stdout.splitlines() if line]

    def json(self, sql: str):
        rows = self.run(sql)
        return json.loads(rows[0]) if rows else None


def lit(value: str) -> str:
    return "'" + value.replace("'", "''") + "'"


def load_questions(path: Path) -> list[dict]:
    return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]


def main() -> int:
    args = parse_args()
    questions = load_questions(args.questions)
    db = Db(args)
    args.out.mkdir(parents=True, exist_ok=True)

    target = db.json("""
        SELECT json_build_object('id', c."Id", 'classification', c."Classification", 'source', s."Id")
        FROM config."Collections" c JOIN config."Sources" s ON s."CollectionId" = c."Id" AND s."DeletedAt" IS NULL
        WHERE c."Kind" = 'handbook' AND c."DeletedAt" IS NULL LIMIT 1""")
    if not target:
        print("No handbook knowledge base in this database (is the bundle synced?).", file=sys.stderr)
        return 2

    documents = db.json(f"""
        SELECT coalesce(json_object_agg(u."FileName", u."DocumentId"), '{{}}')
        FROM content."Uploads" u
        WHERE u."SourceId" = {lit(target['source'])} AND u."DeletedAt" IS NULL AND u."DocumentId" IS NOT NULL""")
    pages = {q["page"] for q in questions} | {a["page"] for q in questions for a in q.get("also", [])}
    missing = sorted(pages - set(documents))
    if missing:
        print(f"{len(missing)} page(s) of the set have no live handbook document: {', '.join(missing)}", file=sys.stderr)
        return 2

    def expected(q: dict) -> list[str]:
        pages = [q["page"]] + [a["page"] for a in q.get("also", [])]
        return list(dict.fromkeys(documents[p] for p in pages if p in documents))

    running = db.run(f"""
        SELECT 1 FROM content."Jobs" WHERE "DedupKey" = 'eval:' || {lit(target['id'])} AND "State" = 'running'""")
    if running:
        print("An evaluation of the handbook is already running; it cannot read this set. Run again when it has finished.",
              file=sys.stderr)
        return 2

    rows = ",\n".join(
        f"({lit(q['id'])}, {lit(q['question'])}, ARRAY[{', '.join(lit(d) for d in expected(q))}]::uuid[])" for q in questions)
    classification = lit(target["classification"])
    collection = lit(target["id"])
    # UUID v7 on Postgres 17 (as nightly.sh): the millisecond time over a random v4, version bits 7.
    uuid7 = """encode(set_bit(set_bit(overlay(uuid_send(gen_random_uuid()) PLACING
               substring(int8send(floor(extract(epoch FROM clock_timestamp()) * 1000)::bigint) FROM 3) FROM 1 FOR 6), 52, 1), 53, 1),
               'hex')::uuid"""
    started = db.run(f"""
        BEGIN;
        INSERT INTO content."EvaluationSets" ("Id", "CollectionId", "Classification")
        VALUES ({uuid7}, {collection}, {classification}) ON CONFLICT ("CollectionId") DO NOTHING;
        WITH s AS (SELECT "Id" FROM content."EvaluationSets" WHERE "CollectionId" = {collection})
        DELETE FROM content."EvaluationQuestions" q USING s WHERE q."SetId" = s."Id" AND q."CreatedBy" = {lit(CREATED_BY)};
        WITH s AS (SELECT "Id" FROM content."EvaluationSets" WHERE "CollectionId" = {collection}),
             v (key, question, docs) AS (VALUES {rows})
        INSERT INTO content."EvaluationQuestions" ("Id", "SetId", "Classification", "Layer", "Question", "ExpectedDocumentIds", "Origin", "CreatedBy", "State")
        SELECT {uuid7}, s."Id", {classification}, 'human', v.question, v.docs, jsonb_build_object('handbookQuestion', v.key), {lit(CREATED_BY)}, 'active'
        FROM s, v;
        INSERT INTO content."Jobs" ("Id", "Class", "DepartmentId", "TeamId", "Classification", "DedupKey", "Payload", "MaxAttempts")
        VALUES ({uuid7}, 'eval', NULL, NULL, {classification}, 'eval:' || {collection},
                jsonb_build_object('kind', 'on-demand', 'collectionId', {collection}, 'variants', jsonb_build_array('hybrid')), 2)
        ON CONFLICT ("DedupKey") WHERE "State" IN ('queued','running') DO NOTHING;
        SELECT pg_notify('rag_jobs', 'eval');
        COMMIT;
        SELECT to_char(now() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"');""")[-1]

    deadline = time.monotonic() + args.timeout
    run = None
    while time.monotonic() < deadline:
        run = db.json(f"""
            SELECT json_build_object('id', r."Id", 'k', r."K", 'finished', r."FinishedAt" IS NOT NULL)
            FROM content."EvaluationRuns" r JOIN content."EvaluationSets" s ON s."Id" = r."SetId"
            WHERE s."CollectionId" = {collection} AND r."StartedAt" >= {lit(started)}::timestamptz
            ORDER BY r."StartedAt" DESC LIMIT 1""")
        failed = db.run(f"""
            SELECT 1 FROM content."Jobs" WHERE "DedupKey" = 'eval:' || {collection} AND "State" IN ('failed', 'dead')
              AND "EnqueuedAt" >= {lit(started)}::timestamptz - interval '1 minute'""")
        if run and run["finished"]:
            break
        if failed:
            print("The evaluation job failed; see the worker's log.", file=sys.stderr)
            return 2
        time.sleep(10)
    else:
        print(f"No finished evaluation run within {args.timeout} s.", file=sys.stderr)
        return 2

    ranks = db.json(f"""
        SELECT coalesce(json_object_agg(q."Origin"->>'handbookQuestion', r."ExpectedRank"), '{{}}')
        FROM content."EvaluationResults" r JOIN content."EvaluationQuestions" q ON q."Id" = r."QuestionId"
        WHERE r."RunId" = {lit(run['id'])} AND q."CreatedBy" = {lit(CREATED_BY)}""")
    return report(questions, ranks, run, args)


def report(questions: list[dict], ranks: dict, run: dict, args: argparse.Namespace) -> int:
    def recall(group: list[dict]) -> float:
        hits = sum(1 for q in group if (ranks.get(q["id"]) or 99) <= 5)
        return hits / len(group) if group else 0.0

    scored = [q for q in questions if q["id"] in ranks]
    overall = recall(questions)  # a question without a result counts as a miss
    by = {name: defaultdict(list) for name in ("lang", "kind")}
    for q in questions:
        for name in by:
            by[name][q[name]].append(q)
    baseline = [q for q in questions if q.get("baseline")]
    misses = [q for q in questions if (ranks.get(q["id"]) or 99) > 5]

    lines = [f"# The handbook's evaluation (run {run['id']}, k = {run['k']})", "",
             f"**recall@5: {overall:.1%}** ({len(questions) - len(misses)} of {len(questions)} questions; "
             f"{len(questions) - len(scored)} without a result, counted as misses)", ""]
    if args.threshold is not None:
        lines += [f"Threshold {args.threshold:.0%}: {'passed' if overall >= args.threshold else 'FAILED'}", ""]
    lines += ["| Group | Questions | recall@5 |", "|---|---|---|"]
    for name, groups in by.items():
        for key in sorted(groups):
            lines.append(f"| {name} {key} | {len(groups[key])} | {recall(groups[key]):.1%} |")
    lines.append(f"| step 0's twenty | {len(baseline)} | {recall(baseline):.1%} |")
    lines += ["", "## Misses (rank of the expected page in the top k, or none)", ""]
    lines += [f"- {q['id']} ({q['lang']}, {q['kind']}): {q['page']} › {q['section']}: "
              f"{ranks.get(q['id']) or 'none'}" for q in misses]
    (args.out / "report.md").write_text("\n".join(lines) + "\n", encoding="utf-8")
    (args.out / "results.json").write_text(json.dumps(
        {"run": run["id"], "k": run["k"], "recall_at_5": overall, "ranks": ranks}, indent=2) + "\n", encoding="utf-8")
    print(f"recall@5 {overall:.1%} over {len(questions)} questions ({len(questions) - len(scored)} without a result); report in {args.out / 'report.md'}")
    if args.threshold is not None and overall < args.threshold:
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
