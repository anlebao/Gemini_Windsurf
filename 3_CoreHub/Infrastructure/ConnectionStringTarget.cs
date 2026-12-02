using Npgsql;

namespace VanAn.CoreHub.Infrastructure
{
    /// <summary>
    /// PostgreSQL connection-string target inspection for operational startup logs.
    /// Never exposes credentials — only host/port/database.
    /// </summary>
    public static class ConnectionStringTarget
    {
        public static bool TryGetPostgresTarget(string? connectionString, out string host, out int port, out string database)
        {
            host = string.Empty;
            database = string.Empty;
            port = 5432;

            if (string.IsNullOrWhiteSpace(connectionString)
                || connectionString.StartsWith("Data Source=", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            try
            {
                var builder = new NpgsqlConnectionStringBuilder(connectionString);
                host = builder.Host ?? string.Empty;
                port = builder.Port;
                database = builder.Database ?? string.Empty;
                return !string.IsNullOrWhiteSpace(host);
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        public static string DescribePostgresTarget(string? connectionString)
        {
            return TryGetPostgresTarget(connectionString, out string host, out int port, out string database)
                ? $"{host}:{port}/{database}"
                : "not-postgresql-or-unparseable";
        }

        public static bool IsSamePostgresDatabase(string? left, string? right)
        {
            if (!TryGetPostgresTarget(left, out string leftHost, out int leftPort, out string leftDatabase)
                || !TryGetPostgresTarget(right, out string rightHost, out int rightPort, out string rightDatabase))
            {
                return false;
            }

            return string.Equals(leftHost, rightHost, StringComparison.OrdinalIgnoreCase)
                && leftPort == rightPort
                && string.Equals(leftDatabase, rightDatabase, StringComparison.OrdinalIgnoreCase);
        }
    }
}
