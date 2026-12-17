using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace IntoChat.OS.Modules.Postgres.Tables;

[AttributeUsage(AttributeTargets.Property)]
public sealed class TableKeyAttribute : Attribute;

public interface ITable<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TRow> where TRow : class
{
    TableDefinition Definition { get; }
    Task<AcceptedTable> Define();
    Task<bool> Upsert(TRow row);
    Task<TRow?> Read(string key);
    Task<bool> Delete(string key);
    Task<IReadOnlyList<TRow>> Page(int skip = 0, int take = 50);
}

public static class TypedTableExtensions
{
    public static ITable<TRow> Typed<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.PublicProperties)] TRow>(
        this ITable table,
        JsonSerializerOptions? jsonOptions = null)
        where TRow : class
        => new TypedTable<TRow>(table, jsonOptions);
}
