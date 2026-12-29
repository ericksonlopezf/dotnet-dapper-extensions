// Copyright © Erickson Lopez. MIT License.
using System;
using EricksonLopez.DapperExtensions.Resilience;

namespace EricksonLopez.DapperExtensions.DependencyInjection;

/// <summary>
/// Represents configuration options for Dapper extensions services and type handler registrations.
/// </summary>
public sealed class DapperExtensionsOptions
{
    /// <summary>
    /// Gets or sets a value indicating whether standard Dapper type handlers
    /// (<see cref="DateOnly"/>, <see cref="TimeOnly"/>) are registered in Dapper's global registry automatically.
    /// </summary>
    /// <value><see langword="true"/> to register standard type handlers automatically; otherwise, <see langword="false"/>. The default is <see langword="true"/>.</value>
    public bool RegisterStandardTypeHandlers { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether singleton instances of provider-specific
    /// <see cref="ISqlTransientErrorDetector"/> services are registered in the dependency injection container.
    /// </summary>
    /// <value><see langword="true"/> to register provider-specific transient error detectors; otherwise, <see langword="false"/>. The default is <see langword="true"/>.</value>
    public bool RegisterTransientErrorDetectors { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether keyed <see cref="EricksonLopez.Resilience.IResiliencePipeline"/> singletons
    /// are registered automatically via <see cref="DapperExtensionsServiceCollectionExtensions.AddDapperResiliencePipelines"/>.
    /// </summary>
    /// <value><see langword="true"/> to register default keyed resilience pipelines; otherwise, <see langword="false"/>. The default is <see langword="false"/>.</value>
    public bool RegisterResiliencePipelines { get; set; }

    /// <summary>
    /// Gets or sets an optional provider key from <see cref="DapperServiceKeys"/> (for example, <see cref="DapperServiceKeys.PostgreSql"/>)
    /// to pin as the default unkeyed <see cref="ISqlTransientErrorDetector"/> service for single-provider applications.
    /// </summary>
    /// <value>A provider key constant from <see cref="DapperServiceKeys"/>, or <see langword="null"/> to leave the unkeyed detector unregistered. The default is <see langword="null"/>.</value>
    public string? DefaultProviderKey { get; set; }
}
