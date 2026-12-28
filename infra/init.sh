#!/bin/sh
set -eu
if psql -U postgres -tAc "SELECT datname FROM pg_database" | grep -qx governance; then exit 0; fi
psql -v ON_ERROR_STOP=1 -U postgres <<SQL
CREATE ROLE gateway LOGIN PASSWORD '$APP_SECRET';
CREATE ROLE orders LOGIN PASSWORD '$MOCK_SECRET';
CREATE DATABASE governance;
CREATE DATABASE business OWNER orders;
REVOKE CONNECT ON DATABASE governance FROM PUBLIC;
REVOKE CONNECT ON DATABASE business FROM PUBLIC;
GRANT CONNECT ON DATABASE governance TO gateway;
SQL
