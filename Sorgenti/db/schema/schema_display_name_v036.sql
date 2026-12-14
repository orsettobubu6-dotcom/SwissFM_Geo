-- SwissFM Geo C# v0.3.6: optional display name on fm_users (ADD-ONLY).
-- Do not run this file twice as raw SQL: ADD COLUMN is not idempotent.
-- The application applies it only after checking pragma_table_info('fm_users').
-- Fresh --init databases get the column from auth_schema.sql instead.

ALTER TABLE fm_users ADD COLUMN display_name TEXT;
