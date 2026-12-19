using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Sardanapal.Ef.Translation;

public static class SdDbContextOptionsBuilderExtensions
{
    public static DbContextOptionsBuilder UseSdStringComparisonTranslator(this DbContextOptionsBuilder optionsBuilder)
    {
        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(new SdStringComparisonTranslatorExtension());
        return optionsBuilder;
    }

    public static DbContextOptionsBuilder<TContext> UseSdStringComparisonTranslator<TContext>(this DbContextOptionsBuilder<TContext> optionsBuilder)
        where TContext : DbContext
    {
        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder).AddOrUpdateExtension(new SdStringComparisonTranslatorExtension());
        return optionsBuilder;
    }
}
