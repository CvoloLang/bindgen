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
int open_database(const char* filename, database** result);
int close_database_status(database* value);
int prepare_query(database* value, const char* query, int status, statement** result, const char** tail);
int finalize_statement(statement* value);
int release_open_database_slot(void);
int text_length(const char* value);
int text_compare(const char* left, const char* right);
int write_text(char* value);
int read_bytes(const unsigned char* value);
int text_with_buffer(const char* text, char* buffer);
int variadic_text(const char* text, ...);
int address(statement* value);
void reset_statement(statement* value);
