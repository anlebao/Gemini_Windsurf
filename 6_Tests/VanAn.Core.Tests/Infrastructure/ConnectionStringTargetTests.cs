using FluentAssertions;
using VanAn.CoreHub.Infrastructure;
using Xunit;

namespace VanAn.Core.Tests.Infrastructure
{
    public class ConnectionStringTargetTests
    {
        [Fact]
        public void DescribePostgresTarget_ReturnsHostPortDatabase_WithoutCredentials()
        {
            const string connection = "Host=10.148.0.11;Port=5432;Database=VanAnCoreHub;Username=vanan_admin;Password=secret;Maximum Pool Size=100";

            string target = ConnectionStringTarget.DescribePostgresTarget(connection);

            target.Should().Be("10.148.0.11:5432/VanAnCoreHub");
            target.Should().NotContain("secret");
            target.Should().NotContain("vanan_admin");
        }

        [Fact]
        public void IsSamePostgresDatabase_IgnoresCredentialsAndPooling()
        {
            const string business = "Host=postgres;Port=5432;Database=VanAnCoreHub;Username=vanan_admin;Password=one";
            const string accounting = "Host=postgres;Port=5432;Database=VanAnCoreHub;Username=vanan_admin;Password=two;Maximum Pool Size=100";

            ConnectionStringTarget.IsSamePostgresDatabase(accounting, business).Should().BeTrue();
        }

        [Fact]
        public void IsSamePostgresDatabase_DifferentDedicatedHost_IsFalse()
        {
            const string business = "Host=postgres;Port=5432;Database=VanAnCoreHub;Username=vanan_admin;Password=one";
            const string accounting = "Host=10.148.0.11;Port=5432;Database=VanAnCoreHub;Username=vanan_admin;Password=one";

            ConnectionStringTarget.IsSamePostgresDatabase(accounting, business).Should().BeFalse();
        }

        [Fact]
        public void IsSamePostgresDatabase_SameHostDifferentDatabase_IsFalse()
        {
            const string business = "Host=postgres;Port=5432;Database=VanAnCoreHub;Username=vanan_admin;Password=one";
            const string accounting = "Host=postgres;Port=5432;Database=vanan_accounting;Username=vanan_admin;Password=one";

            ConnectionStringTarget.IsSamePostgresDatabase(accounting, business).Should().BeFalse();
        }

        [Theory]
        [InlineData("Data Source=vanan.db")]
        [InlineData("not-a-connection-string")]
        [InlineData(null)]
        public void SqliteOrInvalidConnection_IsNotPostgresTarget(string? connection)
        {
            ConnectionStringTarget.TryGetPostgresTarget(connection, out _, out _, out _).Should().BeFalse();
            ConnectionStringTarget.DescribePostgresTarget(connection).Should().Be("not-postgresql-or-unparseable");
        }
    }
}
