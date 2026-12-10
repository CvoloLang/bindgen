#include <sqlite3.h>

int main(void)
{
    if (sqlite3_libversion_number() != 3046001)
    {
        return 1;
    }

    if (!sqlite3_keyword_check("SELECT extra", 6) ||
        sqlite3_keyword_check("SELECT extra", 7) ||
        sqlite3_keyword_check("not_a_keyword", 13) ||
        sqlite3_keyword_check(0, 0))
    {
        return 9;
    }

    sqlite3* database = 0;
    if (sqlite3_open(":memory:", &database) != SQLITE_OK || !database)
    {
        return 2;
    }

    sqlite3_stmt* statement = 0;
    if (sqlite3_prepare_v2(database, "SELECT ?1 + 2", -1, &statement, 0) != SQLITE_OK || !statement)
    {
        sqlite3_close(database);
        return 3;
    }

    int result = 0;
    if (sqlite3_bind_int(statement, 1, 40) != SQLITE_OK)
    {
        result = 4;
    }
    else if (sqlite3_step(statement) != SQLITE_ROW || sqlite3_column_int(statement, 0) != 42)
    {
        result = 5;
    }
    else if (sqlite3_step(statement) != SQLITE_DONE)
    {
        result = 6;
    }

    if (sqlite3_finalize(statement) != SQLITE_OK && result == 0)
    {
        result = 7;
    }

    if (sqlite3_close(database) != SQLITE_OK && result == 0)
    {
        result = 8;
    }

    return result;
}
