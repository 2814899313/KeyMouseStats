using System;
using System.Linq;
using System.Reflection;
using KeyMouseStats;

internal static class V3RegressionAppCategoryTests
{
    private static readonly BindingFlags PrivateStatic = BindingFlags.Static | BindingFlags.NonPublic;
    private static int checks;

    private static void Check(bool ok, string what)
    {
        checks++;
        if (!ok) throw new Exception(what);
    }

    private static int[] Order()
    {
        return (int[])typeof(Dashboard).GetField("AppCategoryOrder", PrivateStatic).GetValue(null);
    }

    private static int[] Shares(long[] categories, long total)
    {
        return (int[])typeof(Dashboard).GetMethod("AppCategoryPercentTenths", PrivateStatic)
            .Invoke(null, new object[] { categories, total });
    }

    private static int Sum(int[] values)
    {
        return values.Sum();
    }

    private static void CheckShares(long[] categories, long total, string label)
    {
        int[] shares = Shares(categories, total);
        Check(shares.Length == categories.Length, label + " retains input length");
        Check(shares.All(delegate(int value) { return value >= 0; }), label + " has no negative share");
        if (total > 0) Check(Sum(shares) == 1000, label + " totals exactly 100.0%");
        else Check(shares.All(delegate(int value) { return value == 0; }), label + " returns all zeroes for nonpositive total");
        for (int i = 0; i < categories.Length; i++)
            if (categories[i] == 0) Check(shares[i] == 0, label + " zero category remains zero at " + i);
    }

    private static void Run()
    {
        int[] order = Order();
        Check(order.Length == 10, "category order has all ten category slots");
        Check(order.OrderBy(delegate(int value) { return value; }).SequenceEqual(Enumerable.Range(0, 10)),
            "category order contains every index 0..9 exactly once");

        int[] equalThree = Shares(new long[] { 1, 1, 1 }, 3);
        Check(Sum(equalThree) == 1000, "three equal categories avoid naive 999-tenths rounding");
        Check(equalThree.SequenceEqual(new int[] { 334, 333, 333 }), "three-way remainder is assigned deterministically");
        int[] equalSeven = Shares(new long[] { 1, 1, 1, 1, 1, 1, 1 }, 7);
        Check(Sum(equalSeven) == 1000, "seven equal categories sum exactly despite independent-rounding loss");
        Check(equalSeven.Count(delegate(int value) { return value == 143; }) == 6
            && equalSeven.Count(delegate(int value) { return value == 142; }) == 1,
            "seven-way largest remainders distribute six tenths");

        long[] majorityAndTiny = { 9991, 1, 1, 1, 1, 1, 1, 1, 1, 1 };
        int[] skewed = Shares(majorityAndTiny, 10000);
        Check(Sum(skewed) == 1000 && skewed[0] == 1000, "dominant category absorbs residual tenths without losing total");
        CheckShares(majorityAndTiny, 10000, "dominant plus tiny categories");

        long[] oneKey = { 1, 0, 0, 0 };
        int[] oneKeyShares = Shares(oneKey, 1);
        Check(oneKeyShares.SequenceEqual(new int[] { 1000, 0, 0, 0 }), "totalKeys=1 assigns all tenths to its only category");
        long[] singleNonzero = { 0, 0, 0, 7, 0, 0 };
        int[] singleShares = Shares(singleNonzero, 7);
        Check(singleShares[3] == 1000 && Sum(singleShares) == 1000,
            "one nonzero category receives exactly 1000 tenths");
        CheckShares(new long[] { 0, 1, 2, 3, 4 }, 10, "proportional distribution");
        CheckShares(new long[] { 0, 1, 2 }, 0, "zero total");
        CheckShares(new long[] { 0, 1, 2 }, -5, "negative total");

        int[] proportions = Shares(new long[] { 1, 2, 3, 4 }, 10);
        for (int i = 0; i < proportions.Length; i++)
            Check(Math.Abs(proportions[i] - (i + 1) * 100) <= 1, "share stays within one tenth of ideal at " + i);
        Console.WriteLine("V3RegressionAppCategoryTests: " + checks + " checks passed");
    }

    private static void Main()
    {
        Environment.ExitCode = KeyMouseStats.Tests.TestDiagnostics.Run("V3RegressionAppCategoryTests", Run);
    }
}
