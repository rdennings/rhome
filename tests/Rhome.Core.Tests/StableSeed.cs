namespace Rhome.Core.Tests;

/// <summary>
/// A seed for <see cref="Random"/> that's the same in every run (issue #146). <see cref="string.GetHashCode()"/> isn't:
/// .NET randomizes string hashes per process, so a fuzz test seeded with it tests different bytes every run, and a
/// failure can't be repeated.
/// </summary>
static class StableSeed
{
    public static int Of(string text) => text.Aggregate(17, (hash, c) => unchecked(hash * 31 + c));
}
