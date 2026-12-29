// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using Npgsql;

namespace EricksonLopez.DapperExtensions.PostgreSql.Configuration;

/// <summary>
/// Validated PostgreSQL connection options enforcing least-privilege runtime database roles (<c>RejectSuperuserUsername = true</c>)
/// so Row-Level Security (<c>FORCE ROW LEVEL SECURITY</c>) cannot be silently bypassed by connecting as <c>postgres</c>.
/// </summary>
public sealed class PostgreSqlConnectionOptions
{
    private static readonly HashSet<string> _prohibitedSuperuserRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        "postgres",
        "root",
        "rdsadmin",
        "rds_superuser",
        "cloudsqlsuperuser",
        "azure_pg_admin"
    };

    /// <summary>
    /// Gets or sets the runtime PostgreSQL connection string.
    /// </summary>
    /// <value>A valid PostgreSQL connection string specifying a non-empty host and database. The default is <see cref="string.Empty"/>.</value>
    public string ConnectionString { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether runtime connections using superuser accounts (such as <c>postgres</c>,
    /// cloud pooler variants like <c>postgres.&lt;project-ref&gt;</c> or <c>postgres@&lt;server&gt;</c>, or <c>root</c>) must be rejected at startup.
    /// </summary>
    /// <value><see langword="true"/> to reject superuser connection strings during validation; otherwise, <see langword="false"/>. The default is <see langword="true"/>.</value>
    public bool RejectSuperuserUsername { get; set; } = true;

    /// <summary>
    /// Validates this options instance and throws <see cref="InvalidOperationException"/> when misconfigured or using a prohibited superuser role.
    /// </summary>
    /// <exception cref="InvalidOperationException"><see cref="ConnectionString"/> is null, whitespace, malformed, omits a host or database, or authenticates with a prohibited superuser role while <see cref="RejectSuperuserUsername"/> is <see langword="true"/>.</exception>
    public void ValidateOrThrow()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            throw new InvalidOperationException("PostgreSQL ConnectionString cannot be null or whitespace.");
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(ConnectionString);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("PostgreSQL ConnectionString is malformed.", ex);
        }

        if (string.IsNullOrWhiteSpace(builder.Host) ||
            HasEmptyHostSegment(builder.Host.AsSpan()) ||
            string.IsNullOrWhiteSpace(builder.Database))
        {
            throw new InvalidOperationException("PostgreSQL ConnectionString must specify valid non-empty Host and Database values.");
        }

        if (RejectSuperuserUsername)
        {
            ReadOnlySpan<char> rawUser = string.IsNullOrWhiteSpace(builder.Username)
                ? Environment.UserName.AsSpan()
                : builder.Username.AsSpan();
            ReadOnlySpan<char> effectiveUser = rawUser.Trim();

            if (effectiveUser.IsEmpty || IsProhibitedSuperuserRole(effectiveUser))
            {
                throw new InvalidOperationException(
                    "Security violation: runtime PostgreSQL connections cannot authenticate as the 'postgres' superuser (or cloud superuser role) because superusers bypass Row-Level Security (RLS). Configure an explicit least-privilege 'app_user' (NOSUPERUSER NOBYPASSRLS) role.");
            }
        }
    }

    private static bool HasEmptyHostSegment(ReadOnlySpan<char> host)
    {
        foreach (Range segment in host.Split(','))
        {
            if (host[segment].IsWhiteSpace())
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsProhibitedSuperuserRole(ReadOnlySpan<char> username)
    {
        var lookup = _prohibitedSuperuserRoles.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.Contains(username))
        {
            return true;
        }

        // Cloud connection poolers (Supabase Supavisor 'postgres.<project-ref>', Azure 'postgres@<server>')
        int dotIndex = username.IndexOf('.');
        if (dotIndex > 0 && lookup.Contains(username[..dotIndex]))
        {
            return true;
        }

        int atIndex = username.IndexOf('@');
        if (atIndex > 0 && lookup.Contains(username[..atIndex]))
        {
            return true;
        }

        return false;
    }
}
