-- Creates the role the game apps connect with and grants it data access to the
-- "QBank" and "Game" schemas only. Run AFTER the migrations (migrate.sh), as a superuser:
--
--   SVOYAIGRA_APP_PASSWORD=<password> psql -X -v db=svoyaigra -v owner=<owner> \
--     -v app=<app> [-v app_conn_limit=4] -f setup-app-role.sql
--
-- The password may also come as -v app_password=<password> or a \set line piped in before the file;
-- without one, an existing role keeps its password. Idempotent: safe to run again, e.g. after
-- a migration that added a table.
--
-- What the app role gets:
--   CONNECT on the database, USAGE on "QBank" and "Game";
--   SELECT/INSERT/UPDATE/DELETE on their tables, USAGE/SELECT on their sequences,
--   now and for every table the owner creates later (ALTER DEFAULT PRIVILEGES ... IN SCHEMA);
--   read-only access to the EF migration history.
-- What it does not get: CREATE anywhere, TRUNCATE, any other schema of the database
-- (other applications may share it), more than app_conn_limit connections.
-- synchronous_commit is forced on for the role: a server tuned with it off could lose the
-- last game results on a crash, and the game writes too little for it to matter.

\set ON_ERROR_STOP on

\if :{?db}
\else
  DO $$ BEGIN RAISE EXCEPTION 'setup-app-role.sql: pass -v db=<database>'; END $$;
\endif
\if :{?owner}
\else
  DO $$ BEGIN RAISE EXCEPTION 'setup-app-role.sql: pass -v owner=<schema owner role>'; END $$;
\endif
\if :{?app}
\else
  DO $$ BEGIN RAISE EXCEPTION 'setup-app-role.sql: pass -v app=<app role>'; END $$;
\endif
\if :{?app_conn_limit}
\else
  \set app_conn_limit 4
\endif
\if :{?app_password}
\else
  \getenv app_password SVOYAIGRA_APP_PASSWORD
\endif

\connect :"db"

SET log_statement = 'none';

-- psql variables are not expanded inside DO bodies; hand them over as settings.
SELECT set_config('svoyaigra.owner', :'owner', false) AS owner,
       set_config('svoyaigra.app', :'app', false) AS app \gset ignored_

DO $$
DECLARE
  owner_name text := current_setting('svoyaigra.owner');
  bad text;
BEGIN
  IF current_setting('svoyaigra.owner') = current_setting('svoyaigra.app') THEN
    RAISE EXCEPTION 'the app role must not be the schema owner';
  END IF;
  IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = owner_name) THEN
    RAISE EXCEPTION 'owner role % does not exist', owner_name;
  END IF;
  -- Schemas come from the migrations, run as the owner. Without them the default privileges
  -- below would have nothing to attach to.
  SELECT string_agg(s, ', ') INTO bad
  FROM unnest(ARRAY['QBank', 'Game']) AS s
  WHERE NOT EXISTS (SELECT 1 FROM pg_namespace WHERE nspname = s);
  IF bad IS NOT NULL THEN
    RAISE EXCEPTION 'schema(s) % missing: run migrate.sh first', bad;
  END IF;
  -- ALTER DEFAULT PRIVILEGES FOR ROLE owner only covers objects the owner creates. A table made
  -- by another role (a superuser running the migrations) would stay invisible to the app later.
  SELECT string_agg(format('%I.%I (%s)', n.nspname, c.relname, pg_get_userbyid(c.relowner)), ', ') INTO bad
  FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
  WHERE n.nspname IN ('QBank', 'Game') AND c.relkind IN ('r', 'p', 'S', 'v', 'm')
    AND c.relowner <> (SELECT oid FROM pg_roles WHERE rolname = owner_name);
  IF bad IS NOT NULL THEN
    RAISE EXCEPTION 'objects not owned by %: %', owner_name, bad;
  END IF;
END $$;

SELECT format('CREATE ROLE %I LOGIN', :'app')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'app') \gexec

ALTER ROLE :"app" WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT
  CONNECTION LIMIT :app_conn_limit;
\if :{?app_password}
ALTER ROLE :"app" WITH PASSWORD :'app_password';
\endif
ALTER ROLE :"app" IN DATABASE :"db" SET synchronous_commit = on;

GRANT CONNECT ON DATABASE :"db" TO :"app";
GRANT USAGE ON SCHEMA "QBank", "Game" TO :"app";

-- Tables the owner creates from now on (the explicit IN SCHEMA keeps this away from other schemas).
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA "QBank", "Game"
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO :"app";
ALTER DEFAULT PRIVILEGES FOR ROLE :"owner" IN SCHEMA "QBank", "Game"
  GRANT USAGE, SELECT ON SEQUENCES TO :"app";

-- Tables that already exist.
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA "QBank", "Game" TO :"app";
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA "QBank", "Game" TO :"app";

-- The migration history belongs to the owner; the app may read it, never write it.
REVOKE INSERT, UPDATE, DELETE ON "QBank"."__EFMigrationsHistory", "Game"."__EFMigrationsHistory" FROM :"app";

SELECT r.rolname, r.rolconnlimit, r.rolcanlogin, s.setconfig
FROM pg_roles r
LEFT JOIN pg_db_role_setting s ON s.setrole = r.oid AND s.setdatabase = (SELECT oid FROM pg_database WHERE datname = :'db')
WHERE r.rolname = :'app';

SELECT n.nspname AS schema, c.relname AS object, c.relkind AS kind, c.relacl AS acl
FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE n.nspname IN ('QBank', 'Game') AND c.relkind IN ('r', 'S')
ORDER BY 1, 3, 2;
