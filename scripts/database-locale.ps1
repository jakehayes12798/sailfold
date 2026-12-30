# The locale every Sailfold database is created with. PostgreSQL's built-in C.UTF-8 sorts and compares the same way on
# every operating system, so an index never depends on the host's C library. Dot-source this file.

# The clause to append to CREATE DATABASE. template0 is the only template that accepts a locale other than the server's.
$SailfoldDatabaseLocale = "TEMPLATE template0 ENCODING 'UTF8' LOCALE_PROVIDER builtin BUILTIN_LOCALE 'C.UTF-8'"
