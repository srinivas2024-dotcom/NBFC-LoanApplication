-- Runs once, on first start of an empty data volume: one login + one database per service.
CREATE ROLE nbfc LOGIN PASSWORD 'nbfc';

CREATE DATABASE identity_db OWNER nbfc;
CREATE DATABASE customer_db OWNER nbfc;
CREATE DATABASE loan_db OWNER nbfc;
CREATE DATABASE credit_db OWNER nbfc;
CREATE DATABASE disbursement_db OWNER nbfc;
CREATE DATABASE notification_db OWNER nbfc;
