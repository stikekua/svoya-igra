using Microsoft.Extensions.Configuration;
using SvoyaIgra.Dal;
using SvoyaIgra.Shared.Entities;

namespace SvoyaIgra.Tests;

public class DatabaseConfigurationTests
{
    private static IConfiguration Config(string? provider) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { [DatabaseConfiguration.ProviderKey] = provider })
        .Build();

    [Theory]
    [InlineData(null, DatabaseProvider.SqlServer)]
    [InlineData("", DatabaseProvider.SqlServer)]
    [InlineData("SqlServer", DatabaseProvider.SqlServer)]
    [InlineData("postgresql", DatabaseProvider.PostgreSql)]
    public void Provider_comes_from_settings_and_defaults_to_sql_server(string? setting, DatabaseProvider expected)
    {
        Assert.Equal(expected, DatabaseConfiguration.GetDatabaseProvider(Config(setting)));
    }

    [Fact]
    public void Unknown_provider_fails_with_a_clear_message()
    {
        var error = Assert.Throws<InvalidOperationException>(() => DatabaseConfiguration.GetDatabaseProvider(Config("Oracle")));

        Assert.Contains("Oracle", error.Message);
        Assert.Contains("PostgreSql", error.Message);
    }
}
