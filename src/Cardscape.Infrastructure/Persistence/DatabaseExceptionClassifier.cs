using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using Npgsql;

namespace Cardscape.Infrastructure.Persistence;

internal static class DatabaseExceptionClassifier
{
    public static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return exception.InnerException switch
        {
            SqliteException sqlite =>
                // SQLITE_CONSTRAINT_UNIQUE and SQLITE_CONSTRAINT_PRIMARYKEY.
                sqlite.SqliteErrorCode == 19 && sqlite.SqliteExtendedErrorCode is 2067 or 1555,
            PostgresException postgres => postgres.SqlState == PostgresErrorCodes.UniqueViolation,
            MySqlException mysql => mysql.Number == 1062,
            // MariaDB runs on its own driver (ADR 0013).
            MySqlConnector.MySqlException mariaDb =>
                mariaDb.ErrorCode == MySqlConnector.MySqlErrorCode.DuplicateKeyEntry,
            _ => false
        };
    }
}
