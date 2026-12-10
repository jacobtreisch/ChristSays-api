-- Christ Says shares the Postgres server with your other apps, with its own database and login.
-- Run once as the postgres superuser (psql, TablePlus, pgAdmin), one statement at a time.
-- Replace the password below with a new random one first, put the same password in the
-- ConnectionStrings__ChristSays variable in Coolify, and don't commit the real password.

CREATE ROLE christsays_app LOGIN PASSWORD 'CHANGE_ME_to_a_long_random_password';

-- The app owns its own database only: it creates and updates its own tables (migrations) at startup,
-- including the citext extension, which a database owner is allowed to add. It has no rights on other databases.
CREATE DATABASE christsays OWNER christsays_app;
