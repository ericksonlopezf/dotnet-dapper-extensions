// Copyright © Erickson Lopez. MIT License.
using System;
using System.Data;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace EricksonLopez.DapperExtensions.MultiMap;

internal static class MultiMapParserCache<
    [DynamicallyAccessedMembers(
        DynamicallyAccessedMemberTypes.PublicMethods |
        DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
TEntity>
{
    public static readonly Func<IDataReader, object>? Parser = InitializeParser();

    private static Func<IDataReader, object>? InitializeParser()
    {
        var factoryMethod = typeof(TEntity).GetMethod("GetMultiMapReaderFactory", BindingFlags.Public | BindingFlags.Static);
        if (factoryMethod?.Invoke(null, null) is Func<IDataReader, object> factory)
        {
            return factory;
        }

        if (typeof(IDataReaderMapper<TEntity>).IsAssignableFrom(typeof(TEntity)))
        {
            if (typeof(TEntity).IsValueType)
            {
                var mapper = (IDataReaderMapper<TEntity>)(object)default(TEntity)!;
                return reader => mapper.Map(reader)!;
            }

            var ctor = typeof(TEntity).GetConstructor(Type.EmptyTypes);
            if (ctor != null)
            {
                var mapper = (IDataReaderMapper<TEntity>)ctor.Invoke(null);
                return reader => mapper.Map(reader)!;
            }
        }

        return null;
    }
}
