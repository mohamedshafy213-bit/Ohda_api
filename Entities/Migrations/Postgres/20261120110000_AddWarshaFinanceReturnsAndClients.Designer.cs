using System;
using Entities.Models.Databases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Entities.Migrations.Postgres
{
    [DbContext(typeof(RepositoryContext))]
    [Migration("20261120110000_AddWarshaFinanceReturnsAndClients")]
    partial class AddWarshaFinanceReturnsAndClients
    {
        protected override void BuildTargetModel(ModelBuilder modelBuilder)
        {
        }
    }
}
