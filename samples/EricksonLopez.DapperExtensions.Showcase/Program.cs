// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level00_Conceptual;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level01_QuickStart;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level02_Configuration;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level03_RealWorldUseCases;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level04_AdvancedIntegration;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level05_BulkProcessing;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level06_ErrorHandlingAndResilience;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level07_ScalabilityAndPerformance;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level08_Customization;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level09_ObservabilityAndHealth;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level10_EnterpriseArchitecture;
using EricksonLopez.DapperExtensions.Showcase.Levels.Level11_ComprehensiveApiCoverage;

namespace EricksonLopez.DapperExtensions.Showcase;

public static class Program
{
    private static readonly ILevel[] _levels =
    [
        new ConceptualOverview(),
        new QuickStartDemo(),
        new ConfigurationDemo(),
        new PaginationAndCrudDemo(),
        new UnitOfWorkAndMultiMapDemo(),
        new BulkOperationsDemo(),
        new ResilienceAndSavepointDemo(),
        new NativeAotAndPerformanceDemo(),
        new CustomDetectorAndHandlerDemo(),
        new OpenTelemetryAndHealthChecksDemo(),
        new EnterprisePatternsDemo(),
        new Level11_ComprehensiveApiCoverageDemo()
    ];

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        PrintBanner();

        bool runAll = false;
        int? targetLevel = null;

        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] is "--all" or "-a")
            {
                runAll = true;
                break;
            }

            if (args[i] is "--level" or "-l" && i + 1 < args.Length && int.TryParse(args[i + 1], out var lvl))
            {
                targetLevel = lvl;
                break;
            }
        }

        try
        {
            if (targetLevel.HasValue)
            {
                return await RunSingleLevelAsync(targetLevel.Value).ConfigureAwait(false);
            }

            if (runAll || Console.IsInputRedirected)
            {
                return await RunAllLevelsAsync().ConfigureAwait(false);
            }

            return await RunInteractiveMenuAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"\n[CRITICAL ERROR IN SHOWCASE]: {ex.Message}\n{ex.StackTrace}");
            Console.ResetColor();
            return 1;
        }
    }

    private static void PrintBanner()
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("""
================================================================================
   ERICKSONLOPEZ.DAPPEREXTENSIONS — SHOWCASE & OFFICIAL REFERENCE
   "Raw SQL, Managed Infrastructure" — .NET 10 & Native AOT
================================================================================
""");
        Console.ResetColor();
    }

    private static async Task<int> RunSingleLevelAsync(int levelNumber)
    {
        foreach (var level in _levels)
        {
            if (level.LevelNumber == levelNumber)
            {
                var sw = Stopwatch.StartNew();
                await level.RunAsync().ConfigureAwait(false);
                sw.Stop();
                Console.WriteLine($"  [Timing] Level {level.LevelNumber:D2} ({level.Title}) completed in {sw.ElapsedMilliseconds} ms.");
                return 0;
            }
        }

        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"Unknown level: {levelNumber}. Valid levels: 0 to {_levels.Length - 1}.");
        Console.ResetColor();
        return 1;
    }

    private static async Task<int> RunAllLevelsAsync()
    {
        var totalSw = Stopwatch.StartNew();

        foreach (var level in _levels)
        {
            var levelSw = Stopwatch.StartNew();
            await level.RunAsync().ConfigureAwait(false);
            levelSw.Stop();
            Console.WriteLine($"  [Timing] Level {level.LevelNumber:D2} ({level.Title}) completed in {levelSw.ElapsedMilliseconds} ms.");
        }

        totalSw.Stop();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"""

================================================================================
  ✔ ALL {_levels.Length} SHOWCASE LEVELS EXECUTED SUCCESSFULLY ({totalSw.ElapsedMilliseconds} ms total)
================================================================================
""");
        Console.ResetColor();
        return 0;
    }

    private static async Task<int> RunInteractiveMenuAsync()
    {
        while (true)
        {
            if (!Console.IsOutputRedirected)
            {
                Console.Clear();
                PrintBanner();
            }

            Console.WriteLine("Select a Showcase level to execute:");
            foreach (var level in _levels)
            {
                Console.WriteLine($"  [{level.LevelNumber,2}] {level.Title}");
            }

            Console.WriteLine("  [ A] Run all levels sequentially");
            Console.WriteLine("  [ Q] Quit");
            Console.Write("\nChoice: ");

            var input = Console.ReadLine()?.Trim();
            if (string.IsNullOrEmpty(input) || input.Equals("Q", StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            if (input.Equals("A", StringComparison.OrdinalIgnoreCase))
            {
                return await RunAllLevelsAsync().ConfigureAwait(false);
            }

            if (int.TryParse(input, out int selected))
            {
                await RunSingleLevelAsync(selected).ConfigureAwait(false);
                Console.WriteLine("\nPress Enter to return to menu...");
                Console.ReadLine();
            }
            else
            {
                Console.WriteLine($"Invalid selection '{input}'.");
            }
        }
    }
}
