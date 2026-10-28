#!/bin/sh
# Applies the PostgreSQL EF Core migrations (schemas "QBank" and "Game") as the schema owner.
# Needs the .NET SDK and this repository; run from anywhere (Git Bash on Windows, sh on Linux):
#
#   ConnectionStrings__SvoyaIgraDbMigrations='Host=<host>;Port=5432;Database=<db>;Username=<owner>;Password=<password>' \
#     sh deploy/postgresql/migrate.sh
#
# The owner connection string is read from the environment only (a real environment variable
# wins over any .env, see CLAUDE.md), so the owner password never has to sit in the game's .env.
# A machine without the SDK applies the same migrations from SQL instead, as the owner:
#   psql -v ON_ERROR_STOP=1 -f deploy/postgresql/sql/qbank.sql -f deploy/postgresql/sql/game.sql
# (kept in step with the migrations by deploy/postgresql/generate-sql.sh).
set -eu

if [ -z "${ConnectionStrings__SvoyaIgraDbMigrations:-}" ]; then
  echo "migrate.sh: set ConnectionStrings__SvoyaIgraDbMigrations (owner role connection string)" >&2
  exit 3
fi

repo=$(cd "$(dirname "$0")/../.." && pwd)
cd "$repo/SvoyaIgra/SvoyaIgra.DbMigrations"

dotnet tool restore >/dev/null
for context in QBankDbMigrationPostgreSqlContext GameDbMigrationPostgreSqlContext; do
  echo "== $context"
  dotnet ef database update --context "$context"
done
for context in QBankDbMigrationPostgreSqlContext GameDbMigrationPostgreSqlContext; do
  echo "== $context applied:"
  dotnet ef migrations list --context "$context" --no-build
done
