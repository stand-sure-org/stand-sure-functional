namespace StandSure.Functional.Analyzers.Tests;

using System.Threading.Tasks;

using AwesomeAssertions;

using StandSure.Functional.CodeFixes;

using Xunit;

/// <summary>
/// The SSF2001 fix: a <c>try</c> whose block is one <c>return</c> and whose catches each return an <c>Error</c> becomes
/// <c>return Try.Run(() => expr).MapError(...)</c>. Each fixed snippet must also compile with no warnings. Not offered
/// outside that shape, for catches <c>Try</c> never reaches, or where the rewrite would not compile cleanly.
/// </summary>
public sealed class TryCatchInResultMemberCodeFixTests
{
    private const string Header = """
                                  using System;
                                  using System.IO;
                                  using System.Threading;
                                  using System.Threading.Tasks;
                                  using StandSure.Functional;
                                  public sealed class AppException(string message, int code) : Exception(message) { public int Code { get; } = code; }
                                  public static class Probe
                                  {

                                  """;

    private const string Footer = "\n}\n";

    [Theory]
    [InlineData( // one typed catch with a variable
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException ex) { return Error.Validation(\"parse.format\", ex.Message); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception is FormatException ex ? Error.Validation(\"parse.format\", ex.Message) : error); }")]
    [InlineData( // a typed catch without a variable
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation(\"parse.format\", \"bad\"); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception is FormatException ? Error.Validation(\"parse.format\", \"bad\") : error); }")]
    [InlineData( // a filter that needs parentheses after &&
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (AppException ex) when (ex.Code > 0 || s.Length == 0) { return Error.Validation(\"a\", \"b\"); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception is AppException ex && (ex.Code > 0 || s.Length == 0) ? Error.Validation(\"a\", \"b\") : error); }")]
    [InlineData( // a filter that does not
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (AppException ex) when (ex.Code > 0) { return Error.Validation(\"a\", \"b\"); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception is AppException ex && ex.Code > 0 ? Error.Validation(\"a\", \"b\") : error); }")]
    [InlineData( // a returned conditional is parenthesized
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return s.Length == 0 ? Error.Validation(\"a\", \"empty\") : Error.Validation(\"a\", \"bad\"); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception is FormatException ? (s.Length == 0 ? Error.Validation(\"a\", \"empty\") : Error.Validation(\"a\", \"bad\")) : error); }")]
    [InlineData( // several catches: a switch, in source order
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException ex) { return Error.Validation(\"a\", ex.Message); } catch (OverflowException) { return Error.Validation(\"b\", \"big\"); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception switch { FormatException ex => Error.Validation(\"a\", ex.Message), OverflowException => Error.Validation(\"b\", \"big\"), _ => error }); }")]
    [InlineData( // several catches with a filter and a trailing bare catch
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (AppException ex) when (ex.Code > 0) { return Error.Validation(\"a\", \"b\"); } catch { return Error.Unexpected(\"c\", \"d\"); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception switch { AppException ex when ex.Code > 0 => Error.Validation(\"a\", \"b\"), _ => Error.Unexpected(\"c\", \"d\") }); }")]
    [InlineData( // a single bare catch
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch { return Error.Unexpected(\"c\", \"d\"); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => Error.Unexpected(\"c\", \"d\")); }")]
    [InlineData( // a single bare catch with a filter
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch when (s.Length > 3) { return Error.Unexpected(\"c\", \"d\"); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => s.Length > 3 ? Error.Unexpected(\"c\", \"d\") : error); }")]
    [InlineData( // a filtered bare catch last: the switch still passes other failures on
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } catch when (s.Length > 3) { return Error.Unexpected(\"c\", \"d\"); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception switch { FormatException => Error.Validation(\"a\", \"b\"), _ when s.Length > 3 => Error.Unexpected(\"c\", \"d\"), _ => error }); }")]
    [InlineData( // catch (Exception)
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (Exception ex) { return Error.Unexpected(\"c\", ex.Message); } }",
        "public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception is Exception ex ? Error.Unexpected(\"c\", ex.Message) : error); }")]
    [InlineData( // a reference type that is not null: a trailing !
        "public static Result<string> Read(string path) { try { return File.ReadAllText(path); } catch (IOException ex) { return Error.Unavailable(\"read.io\", ex.Message); } }",
        "public static Result<string> Read(string path) { return Try.Run(() => File.ReadAllText(path)).MapError(error => error.Exception is IOException ex ? Error.Unavailable(\"read.io\", ex.Message) : error)!; }")]
    [InlineData( // a nullable Result: no !
        "public static Result<string?> Read(string? path) { try { return path; } catch (IOException ex) { return Error.Unavailable(\"read.io\", ex.Message); } }",
        "public static Result<string?> Read(string? path) { return Try.Run(() => path).MapError(error => error.Exception is IOException ex ? Error.Unavailable(\"read.io\", ex.Message) : error); }")]
    [InlineData( // a lambda that returns a Result
        "public static Func<string, Result<int>> Build() => s => { try { return int.Parse(s); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } };",
        "public static Func<string, Result<int>> Build() => s => { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception is FormatException ? Error.Validation(\"a\", \"b\") : error); };")]
    [InlineData( // an outer name 'error' used in a catch: the lambda parameter must not shadow it
        "public static Result<int> Parse(string s, Error error) { try { return int.Parse(s); } catch (FormatException) { return error; } }",
        "public static Result<int> Parse(string s, Error error) { return Try.Run(() => int.Parse(s)).MapError(failure => failure.Exception is FormatException ? error : failure); }")]
    [InlineData( // the try after other statements, across lines
        "public static Result<int> Parse(string s)\n    {\n        var t = s.Trim();\n        try\n        {\n            return int.Parse(t);\n        }\n        catch (FormatException)\n        {\n            return Error.Validation(\"a\", \"b\");\n        }\n    }",
        "public static Result<int> Parse(string s)\n    {\n        var t = s.Trim();\n        return Try.Run(() => int.Parse(t)).MapError(error => error.Exception is FormatException ? Error.Validation(\"a\", \"b\") : error);\n    }")]
    public async Task TryCatch_BecomesTryRunWithMapError_ThatCompiles(string before, string after)
    {
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixOneAsync(new TryCatchInResultMemberAnalyzer(), new TryCatchInResultMemberCodeFix(), Header + before + Footer, ct);

        fixedSource.Should().Be(Header + after + Footer);
        (await CodeFixRun.CompilerProblemsAsync(fixedSource, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task Title_SaysWhichExceptionsEscapeChanges()
    {
        var offered = await CodeFixRun.OfferedAsync(
            new TryCatchInResultMemberAnalyzer(),
            new TryCatchInResultMemberCodeFix(),
            Header + "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } }" + Footer,
            TestContext.Current.CancellationToken);

        offered.Should().ContainSingle().Which.Should().Equal("Use Try.Run and MapError (changes which exceptions escape)");
    }

    [Theory]
    [InlineData( // the try block is more than one return
        "public static Result<int> Parse(string s) { try { var t = s.Trim(); return int.Parse(t); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } }")]
    [InlineData( // a finally
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } finally { s = \"\"; } }")]
    [InlineData( // a catch that rethrows
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } catch (OverflowException) { throw; } }")]
    [InlineData( // a catch that returns a value, not an Error
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return 0; } }")]
    [InlineData( // a catch that returns a Result, not an Error
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Result.Failure<int>(Error.Validation(\"a\", \"b\")); } }")]
    [InlineData( // a catch Try never reaches: cancellation
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } catch (OperationCanceledException) { return Error.Unavailable(\"c\", \"d\"); } }")]
    [InlineData( // a subclass of cancellation
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (TaskCanceledException) { return Error.Unavailable(\"c\", \"d\"); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } }")]
    [InlineData( // an aggregate: Try rethrows one that holds only cancellations
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (AggregateException) { return Error.Unavailable(\"c\", \"d\"); } }")]
    [InlineData( // out of memory
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (OutOfMemoryException) { return Error.Unavailable(\"c\", \"d\"); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } }")]
    [InlineData( // an async member: the sync fix only
        "public static async Task<Result<int>> ParseAsync(string s) { await Task.Yield(); try { return int.Parse(s); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } }")]
    [InlineData( // the returned value's type is not the Result's (int into Result<long>)
        "public static Result<long> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } }")]
    [InlineData( // the returned value is already a Result
        "public static Result<int> Parse(string s) { try { return Inner(s); } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } } static Result<int> Inner(string s) => int.Parse(s);")]
    [InlineData( // the returned value may be null and the Result's type is not nullable
        "public static Result<string> Find(string s) { try { return Lookup(s); } catch (IOException) { return Error.Unavailable(\"a\", \"b\"); } } static string? Lookup(string s) => s.Length > 0 ? s : null;")]
    [InlineData( // a lambda cannot capture a ref parameter (the guard: CS1628)
        "public static Result<int> Parse(ref int x) { try { return x; } catch (FormatException) { return Error.Validation(\"a\", \"b\"); } }")]
    [InlineData( // a comment the rewrite would drop
        "public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { // user typed junk\n return Error.Validation(\"a\", \"b\"); } }")]
    public async Task NotOffered_OutsideTheNarrowShape(string member)
    {
        var offered = await CodeFixRun.OfferedAsync(
            new TryCatchInResultMemberAnalyzer(), new TryCatchInResultMemberCodeFix(), Header + member + Footer, TestContext.Current.CancellationToken);

        offered.Should().NotBeEmpty("the analyzer should still report the try").And.AllSatisfy(titles => titles.Should().BeEmpty());
    }

    [Fact]
    public async Task FixAll_FixesEveryTryInTheDocument()
    {
        const string before = """
                              public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation("a", "b"); } }
                              public static Result<string> Read(string p) { try { return File.ReadAllText(p); } catch (IOException ex) { return Error.Unavailable("c", ex.Message); } }
                              """;
        const string after = """
                             public static Result<int> Parse(string s) { return Try.Run(() => int.Parse(s)).MapError(error => error.Exception is FormatException ? Error.Validation("a", "b") : error); }
                             public static Result<string> Read(string p) { return Try.Run(() => File.ReadAllText(p)).MapError(error => error.Exception is IOException ex ? Error.Unavailable("c", ex.Message) : error)!; }
                             """;
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixAllAsync(
            new TryCatchInResultMemberAnalyzer(), new TryCatchInResultMemberCodeFix(), TryCatchInResultMemberCodeFix.EquivalenceKey, Header + before + Footer, ct);

        fixedSource.Should().Be(Header + after + Footer);
    }

    [Fact]
    public async Task TryOutsideScope_IsQualified()
    {
        const string source = """
                              using System;
                              public static class Probe
                              {
                                  public static StandSure.Functional.Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return StandSure.Functional.Error.Validation("a", "b"); } }
                              }
                              """;
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixOneAsync(new TryCatchInResultMemberAnalyzer(), new TryCatchInResultMemberCodeFix(), source, ct);

        fixedSource.Should().Contain("return global::StandSure.Functional.Try.Run(() => int.Parse(s)).MapError(");
        (await CodeFixRun.CompilerProblemsAsync(fixedSource, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task AMemberNamedTry_IsNotUsed()
    {
        const string source = """
                              using System;
                              using StandSure.Functional;
                              public static class Probe
                              {
                                  private static int Try => 0;
                                  public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation("a", "b"); } }
                              }
                              """;
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixOneAsync(new TryCatchInResultMemberAnalyzer(), new TryCatchInResultMemberCodeFix(), source, ct);

        fixedSource.Should().Contain("return global::StandSure.Functional.Try.Run(() => int.Parse(s)).MapError(");
        (await CodeFixRun.CompilerProblemsAsync(fixedSource, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task ConsumersOwnTry_IsNotUsed()
    {
        const string source = """
                              using System;
                              using StandSure.Functional;
                              namespace Shop
                              {
                                  public static class Try;
                                  public static class Probe
                                  {
                                      public static Result<int> Parse(string s) { try { return int.Parse(s); } catch (FormatException) { return Error.Validation("a", "b"); } }
                                  }
                              }
                              """;
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixOneAsync(new TryCatchInResultMemberAnalyzer(), new TryCatchInResultMemberCodeFix(), source, ct);

        fixedSource.Should().Contain("return global::StandSure.Functional.Try.Run(() => int.Parse(s)).MapError(");
        (await CodeFixRun.CompilerProblemsAsync(fixedSource, ct)).Should().BeEmpty();
    }

    [Fact]
    public void SharedNames_MatchTheAnalyzer() =>
        new TryCatchInResultMemberCodeFix().FixableDiagnosticIds.Should().Equal(Descriptors.TryCatchInResultMember.Id);
}
