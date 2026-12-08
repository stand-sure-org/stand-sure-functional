namespace StandSure.Functional.CodeFixes;

using System.Text;

/// <summary>Turns a C# name into the snake_case used in error codes: <c>FindOrder</c> → <c>find_order</c>.</summary>
internal static class SnakeCase
{
    /// <summary>
    /// The snake_case form of <paramref name="name"/>. A word starts at an upper-case letter after a lower-case letter or
    /// digit, or at the last capital of an acronym (<c>LoadHTTPData</c> → <c>load_http_data</c>).
    /// </summary>
    public static string From(string name)
    {
        var builder = new StringBuilder(name.Length + 4);

        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];

            if (char.IsUpper(c) && i > 0 && StartsWord(name, i))
            {
                builder.Append('_');
            }

            builder.Append(char.ToLowerInvariant(c));
        }

        return builder.ToString();
    }

    private static bool StartsWord(string name, int i)
    {
        var previous = name[i - 1];

        if (char.IsLower(previous) || char.IsDigit(previous))
        {
            return true;
        }

        return char.IsUpper(previous) && i + 1 < name.Length && char.IsLower(name[i + 1]);
    }
}
