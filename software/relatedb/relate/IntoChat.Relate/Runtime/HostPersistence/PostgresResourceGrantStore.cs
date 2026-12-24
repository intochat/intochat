using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using Npgsql;

namespace IntoChat.Host.Persistence;

public sealed class PostgresResourceGrantStore(NpgsqlDataSource dataSource) : IResourceGrantStore
{
    public async Task GrantAsync(ResourceGrant grant, CancellationToken ct = default)
    {
        if (grant.Resource.Brain != grant.OwnerBrain)
        {
            throw new UnauthorizedAccessException(
                $"Cannot grant resource '{grant.Resource}' belonging to brain '{grant.Resource.Brain.Value}' from brain '{grant.OwnerBrain.Value}'.");
        }

        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO resource_grants (owner_brain_id, resource_id, grantee_id, role, granted_at)
            VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (owner_brain_id, resource_id, grantee_id)
            DO UPDATE SET role = EXCLUDED.role, granted_at = EXCLUDED.granted_at
            """);
        _ = cmd.Parameters.AddWithValue(grant.OwnerBrain.Value);
        _ = cmd.Parameters.AddWithValue(grant.Resource.ToString());
        _ = cmd.Parameters.AddWithValue(grant.Grantee.Value);
        _ = cmd.Parameters.AddWithValue((short)grant.Role);
        _ = cmd.Parameters.AddWithValue(grant.GrantedAt);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task RevokeAsync(BrainId ownerBrain, NeuronId resource, AccountId grantee, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("""
            DELETE FROM resource_grants
            WHERE owner_brain_id = $1 AND resource_id = $2 AND grantee_id = $3
            """);
        _ = cmd.Parameters.AddWithValue(ownerBrain.Value);
        _ = cmd.Parameters.AddWithValue(resource.ToString());
        _ = cmd.Parameters.AddWithValue(grantee.Value);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task RevokeAllForGranteeAsync(BrainId ownerBrain, AccountId grantee, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("""
            DELETE FROM resource_grants
            WHERE owner_brain_id = $1 AND grantee_id = $2
            """);
        _ = cmd.Parameters.AddWithValue(ownerBrain.Value);
        _ = cmd.Parameters.AddWithValue(grantee.Value);
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async Task<ResourceGrant[]> ListAsync(BrainId ownerBrain, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("""
            SELECT resource_id, grantee_id, role, granted_at
            FROM resource_grants
            WHERE owner_brain_id = $1
            """);
        _ = cmd.Parameters.AddWithValue(ownerBrain.Value);
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        List<ResourceGrant> results = [];
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            if (NeuronId.TryParse(reader.GetString(0), out var resource))
            {
                results.Add(new ResourceGrant(
                    ownerBrain,
                    resource,
                    new AccountId(reader.GetString(1)),
                    (AccessRole)reader.GetInt16(2),
                    reader.GetFieldValue<DateTimeOffset>(3)));
            }
        }

        return [.. results];
    }

    public async Task<AccessRole?> GetRoleAsync(NeuronId resource, AccountId grantee, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("""
            SELECT role FROM resource_grants
            WHERE owner_brain_id = $1 AND resource_id = $2 AND grantee_id = $3
            """);
        _ = cmd.Parameters.AddWithValue(resource.Brain.Value);
        _ = cmd.Parameters.AddWithValue(resource.ToString());
        _ = cmd.Parameters.AddWithValue(grantee.Value);
        return await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) is short role ? (AccessRole)role : null;
    }
}
