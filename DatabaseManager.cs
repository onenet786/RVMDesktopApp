using Microsoft.Data.SqlClient;
using System;
using System.Data;

namespace RVMDesktopApp;

public static class DatabaseManager
{
    private static readonly string[] ConnectionStringCandidates =
    {
        Environment.GetEnvironmentVariable("RVMDB_CONNECTION") ?? string.Empty,
        @"Server=VITALTEAM\MSSQL2022;Database=RVMDB;Trusted_Connection=True;TrustServerCertificate=True;",
        @"Server=(localdb)\MSSQLLocalDB;Database=RVMDB;Trusted_Connection=True;TrustServerCertificate=True;",
        @"Server=.\SQLEXPRESS;Database=RVMDB;Trusted_Connection=True;TrustServerCertificate=True;"
    };

    private static string? _connectionString;
    private static string ConnectionString => _connectionString ??= ResolveConnectionString();

    private static string ResolveConnectionString()
    {
        foreach (var connectionString in ConnectionStringCandidates)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                continue;
            }

            try
            {
                using var connection = new SqlConnection(connectionString);
                connection.Open();
                return connectionString;
            }
            catch
            {
                // Try next candidate.
            }
        }

        throw new InvalidOperationException(
            "Unable to connect to RVMDB. Install SQL Server LocalDB or SQL Server Express, or set the RVMDB_CONNECTION environment variable to a valid connection string.");
    }

    public static bool TryOpen(out string message)
    {
        try
        {
            using var connection = new SqlConnection(ConnectionString);
            connection.Open();
            message = "Database connected.";
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    public static int GetPoints(string bottleSize, string materialType)
    {
        using var connection = new SqlConnection(ConnectionString);
        using var command = new SqlCommand("dbo.RVM_sp_GetPoints", connection)
        {
            CommandType = CommandType.StoredProcedure
        };

        command.Parameters.Add(new SqlParameter("@BottleSize", SqlDbType.VarChar, 20) { Value = bottleSize });
        command.Parameters.Add(new SqlParameter("@MaterialType", SqlDbType.VarChar, 20) { Value = materialType });

        connection.Open();
        var result = command.ExecuteScalar();
        return result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result);
    }

    public static void SaveTransaction(string bottleSize, string materialType, int pointsAwarded, bool isAccepted)
    {
        using var connection = new SqlConnection(ConnectionString);
        using var command = new SqlCommand("dbo.RVM_sp_SaveTransaction", connection)
        {
            CommandType = CommandType.StoredProcedure
        };

        command.Parameters.Add(new SqlParameter("@BottleSize", SqlDbType.VarChar, 20) { Value = bottleSize });
        command.Parameters.Add(new SqlParameter("@MaterialType", SqlDbType.VarChar, 20) { Value = materialType });
        command.Parameters.Add(new SqlParameter("@PointsAwarded", SqlDbType.Int) { Value = pointsAwarded });
        command.Parameters.Add(new SqlParameter("@IsAccepted", SqlDbType.Bit) { Value = isAccepted });

        connection.Open();
        command.ExecuteNonQuery();
    }

    public static DataTable GetPointSettings() =>
        Get("SELECT PointSettingID, BottleSize, MaterialType, Points, IsActive FROM dbo.PointSettings ORDER BY BottleSize, MaterialType");

    public static DataTable GetTransactions() =>
        Get("SELECT TOP 100 TransactionID, TransactionDate, BottleSize, MaterialType, PointsAwarded, IsAccepted, MachineName FROM dbo.BottleTransactions ORDER BY TransactionID DESC");

    private static DataTable Get(string sql)
    {
        using var adapter = new SqlDataAdapter(sql, ConnectionString);
        var table = new DataTable();
        adapter.Fill(table);
        return table;
    }

    public static void UpdatePoints(int pointSettingId, int points)
    {
        using var connection = new SqlConnection(ConnectionString);
        using var command = new SqlCommand("UPDATE dbo.PointSettings SET Points = @p WHERE PointSettingID = @i", connection);
        command.Parameters.Add(new SqlParameter("@p", SqlDbType.Int) { Value = points });
        command.Parameters.Add(new SqlParameter("@i", SqlDbType.Int) { Value = pointSettingId });

        connection.Open();
        command.ExecuteNonQuery();
    }
}
