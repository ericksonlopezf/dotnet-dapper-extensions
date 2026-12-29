// Copyright © Erickson Lopez. MIT License.
using System.Text.Json.Serialization;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level11_ComprehensiveApiCoverage;
using EricksonLopez.DapperExtensions.Showcase.Models;

namespace EricksonLopez.DapperExtensions.Showcase.Support;

[JsonSourceGenerationOptions(
    PropertyNameCaseInsensitive = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ProductMetadata))]
[JsonSerializable(typeof(ShowcaseJsonData))]
internal sealed partial class ShowcaseJsonContext : JsonSerializerContext
{
}
