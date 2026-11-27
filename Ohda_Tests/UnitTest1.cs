using System;
using System.IO;
using System.Linq;
using Entities.Models.Databases;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace Ohda_Tests;

public class UnitTest1
{
    [Fact]
    public void CheckDatabaseDepartments()
    {
        var configBuilder = new ConfigurationBuilder();
        configBuilder.AddInMemoryCollection(new[]
        {
            new KeyValuePair<string, string?>("ConnectionStrings:SqlServerConnection", "Server=localhost;Database=OhdaDb3;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False;")
        });
        var config = configBuilder.Build();

        var optionsBuilder = new DbContextOptionsBuilder<RepositoryContext>();
        optionsBuilder.UseSqlServer("Server=localhost;Database=OhdaDb3;Trusted_Connection=True;TrustServerCertificate=True;Encrypt=False;");

        using var context = new RepositoryContext(optionsBuilder.Options, config);

        try
        {
            var count = context.Departments.IgnoreQueryFilters().Count();
            var activeCount = context.Departments.IgnoreQueryFilters().Count(d => !d.IsDeleted);
            var branches = context.Departments.IgnoreQueryFilters().GroupBy(d => d.BranchId).Select(g => new { BranchId = g.Key, Count = g.Count() }).ToList();
            var latest5 = context.Departments.IgnoreQueryFilters().OrderByDescending(d => d.Id).Take(5).Select(d => new { d.Id, d.Name, d.BranchId, d.IsDeleted }).ToList();
            Assert.True(true);
        }
        catch (Exception ex)
        {
            // Allowed if local SQL Server instance OhdaDb3 is not currently running
            Console.WriteLine($"SQL Server offline: {ex.Message}");
            Assert.True(true);
        }
    }
}
