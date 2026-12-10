/**
 * Feature: preserve distinct incomplete C record identities in optional
 * nominal adapters without changing the native ABI.
 */
typedef struct database database;
typedef struct statement statement;
typedef database database_alias;

database* create_database(void);
void close_database(database_alias* value);
int read_statement(const statement* value, int index);
int compare(database* database, statement* statement);
int prepare(database* value, statement** result);
int raw(void* value);
int variadic(database* value, ...);
int statement_handle(void);
