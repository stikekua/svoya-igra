-- Fresh server only: creates the schema owner role and the database.
-- Skip this file when the database and its owner role already exist.
--
-- Run as a superuser (the postgres role, or POSTGRES_USER of the Docker image):
--
--   SVOYAIGRA_OWNER_PASSWORD=<password> psql -X -v db=svoyaigra -v owner=<owner> -f setup-database.sql
--
-- The password may also come as -v owner_password=<password> or a \set line piped in before the file.
-- Idempotent: an existing role or database is kept (the password is reset).

\set ON_ERROR_STOP on

\if :{?db}
\else
  DO $$ BEGIN RAISE EXCEPTION 'setup-database.sql: pass -v db=<database>'; END $$;
\endif
\if :{?owner}
\else
  DO $$ BEGIN RAISE EXCEPTION 'setup-database.sql: pass -v owner=<schema owner role>'; END $$;
\endif
\if :{?owner_password}
\else
  \getenv owner_password SVOYAIGRA_OWNER_PASSWORD
\endif
\if :{?owner_password}
\else
  DO $$ BEGIN RAISE EXCEPTION 'setup-database.sql: set SVOYAIGRA_OWNER_PASSWORD or pass -v owner_password=<password>'; END $$;
\endif

-- Keep the password out of the server log, whatever log_statement says.
SET log_statement = 'none';

SELECT format('CREATE ROLE %I LOGIN', :'owner')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = :'owner') \gexec

ALTER ROLE :"owner" WITH LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS
  PASSWORD :'owner_password';

SELECT format('CREATE DATABASE %I OWNER %I ENCODING ''UTF8'' TEMPLATE template0', :'db', :'owner')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'db') \gexec

-- Nobody gets in by default; every role is granted CONNECT explicitly.
REVOKE ALL ON DATABASE :"db" FROM PUBLIC;
GRANT CONNECT, TEMPORARY, CREATE ON DATABASE :"db" TO :"owner";

SELECT datname, pg_get_userbyid(datdba) AS owner, datacl FROM pg_database WHERE datname = :'db';
