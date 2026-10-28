#!/bin/sh
# Checks what the game's app role can and cannot do, by trying it. Run from the game PC (that
# also proves the PC reaches the server) after setup-app-role.sql and copying the data in.
# Connection comes from the standard libpq variables; PSQL may point at a psql binary.
#
#   PGHOST=<host> PGPORT=5432 PGDATABASE=<db> PGUSER=<app role> PGPASSWORD=<password> \
#     sh deploy/postgresql/verify-app-role.sh [--other-db postgres]
#
# --other-db: a database on the same server the app role must NOT get into (default postgres).
# Writes nothing permanent: every write test runs in a transaction that is rolled back.
# Exit code: 0 all checks passed, 1 a check failed, 3 bad arguments.
set -u

PSQL=${PSQL:-psql}
other_db=postgres
while [ $# -gt 0 ]; do
  case $1 in
    --other-db) other_db=$2; shift 2 ;;
    *) echo "verify-app-role.sh: unknown argument $1" >&2; exit 3 ;;
  esac
done
for v in PGHOST PGDATABASE PGUSER PGPASSWORD; do
  eval "val=\${$v:-}"
  if [ -z "$val" ]; then echo "verify-app-role.sh: set $v" >&2; exit 3; fi
done

failed=0
pass() { echo "PASS  $1"; }
fail() { echo "FAIL  $1"; failed=1; }

# q SQL -> prints the single value, fails on any error (an empty answer is a failure too).
q() { "$PSQL" -X -q -A -t -v ON_ERROR_STOP=1 -c "$1" 2>&1; }

# expect VALUE NAME SQL
expect() {
  got=$(q "$3"); rc=$?
  if [ $rc -eq 0 ] && [ "$got" = "$1" ]; then pass "$2"; else fail "$2 (expected '$1', got '$got')"; fi
}

# denied NAME SQL: must fail with "permission denied" - any other error (no connection, typo)
# proves nothing and counts as a failure.
denied() {
  out=$("$PSQL" -X -q -A -t -v ON_ERROR_STOP=1 -c "$2" 2>&1); rc=$?
  case $out in
    *"permission denied"*|*"must be owner"*) pass "$1 is denied" ;;
    *) if [ $rc -eq 0 ]; then fail "$1 was allowed"; else fail "$1 failed for another reason: $out"; fi ;;
  esac
}

echo "Server $PGHOST, database $PGDATABASE, role $PGUSER"

# Positive checks first: if these fail, the negative ones below would prove nothing.
expect "$PGUSER" "connects as $PGUSER" "select current_user"
rows=$(q 'select count(*) from "QBank"."Question"'); rc=$?
case $rows in
  ''|*[!0-9]*) fail "reads QBank.Question (got '$rows')" ;;
  0) fail "reads QBank.Question, but it is empty: copy the data in first" ;;
  *) pass "reads QBank.Question ($rows rows)" ;;
esac
expect t "reads Game.GameSessions" 'select count(*) >= 0 from "Game"."GameSessions"'
expect ok "inserts into QBank.Author (identity sequence) and rolls back" \
  'begin; insert into "QBank"."Author"("Name") values ($$verify-app-role$$); rollback; select $$ok$$'
expect ok "inserts, updates, deletes Game.GameSessions and rolls back" \
  'begin; insert into "Game"."GameSessions"("Id","CreatedAt") values (gen_random_uuid(), now()); update "Game"."GameSessions" set "TopicsConfig" = "TopicsConfig"; delete from "Game"."GameSessions" where "ParametersConfig" is null and "TopicsConfig" is null and "CreatedAt" = now(); rollback; select $$ok$$'
expect on "synchronous_commit is on" 'show synchronous_commit'
limit=$(q 'select rolconnlimit from pg_roles where rolname = current_user')
case $limit in
  ''|-1|*[!0-9-]*) fail "role has a connection limit (got '$limit')" ;;
  *) pass "role has a connection limit ($limit)" ;;
esac

denied "CREATE TABLE in QBank" 'begin; create table "QBank".verify_probe(i int); rollback'
denied "CREATE TABLE in Game" 'begin; create table "Game".verify_probe(i int); rollback'
denied "CREATE TABLE in public" 'begin; create table public.verify_probe(i int); rollback'
denied "CREATE SCHEMA" 'begin; create schema verify_probe; rollback'
denied "ALTER TABLE QBank.Question" 'begin; alter table "QBank"."Question" add column verify_probe int; rollback'
denied "TRUNCATE Game.GameSessions" 'begin; truncate "Game"."GameSessions"; rollback'
denied "writing QBank migration history" \
  'begin; delete from "QBank"."__EFMigrationsHistory"; rollback'

# Other schemas in the same database (another application's) must be out of reach.
expect "" "no USAGE on other schemas" \
  "select string_agg(nspname, ', ') from pg_namespace where has_schema_privilege(oid, 'USAGE') and nspname not in ('QBank', 'Game', 'public', 'information_schema') and nspname not like 'pg\\_%'"
expect "" "no CREATE on any schema" \
  "select string_agg(nspname, ', ') from pg_namespace where has_schema_privilege(oid, 'CREATE')"
expect f "no CREATE on the database" "select has_database_privilege(current_database(), 'CREATE')"
if [ "$(q "select has_database_privilege(current_database(), 'TEMPORARY')")" = t ]; then
  echo "WARN  TEMPORARY on the database (granted to PUBLIC?): harmless, but setup-database.sql revokes it"
fi

out=$(PGDATABASE=$other_db "$PSQL" -X -q -A -t -c 'select 1' 2>&1); rc=$?
if [ $rc -ne 0 ]; then
  case $out in
    *"no pg_hba.conf entry"*|*"permission denied"*|*"not permitted"*) pass "cannot connect to database $other_db" ;;
    *) fail "connecting to $other_db failed for another reason: $out" ;;
  esac
else
  fail "connected to database $other_db"
fi

if [ $failed -eq 0 ]; then echo "ALL CHECKS PASSED"; else echo "SOME CHECKS FAILED"; fi
exit $failed
