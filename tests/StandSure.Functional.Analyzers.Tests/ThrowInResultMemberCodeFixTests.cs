namespace StandSure.Functional.Analyzers.Tests;

using System.Threading.Tasks;

using AwesomeAssertions;

using StandSure.Functional.CodeFixes;

using Xunit;

/// <summary>
/// The SSF2002 fix: a <c>throw</c> in a member that returns a <c>Result</c> becomes <c>return Error.X(code, message)</c>.
/// Each fixed snippet must also compile with no warnings. Not offered where a <c>return</c> would change behavior or
/// would not compile.
/// </summary>
public sealed class ThrowInResultMemberCodeFixTests
{
    private const string Header = """
                                  using System;
                                  using System.Collections.Generic;
                                  using System.Threading.Tasks;
                                  using StandSure.Functional;
                                  public sealed class AppException(string message, params object[] args) : Exception(message) { public object[] Args { get; } = args; }
                                  public static class Probe
                                  {

                                  """;

    private const string Footer = "\n}\n";

    [Theory]
    [InlineData( // a throw statement, with the constructor's message
        "public static Result<int> Find(int id) { if (id == 0) { throw new KeyNotFoundException($\"No order {id}.\"); } return id; }",
        "public static Result<int> Find(int id) { if (id == 0) { return Error.NotFound(\"find.not_found\", $\"No order {id}.\"); } return id; }")]
    [InlineData( // a throw expression in a conditional, target-typed to the Result
        "public static Result<int> Find(int id) => id > 0 ? id : throw new KeyNotFoundException(\"missing\");",
        "public static Result<int> Find(int id) => id > 0 ? id : Error.NotFound(\"find.not_found\", \"missing\");")]
    [InlineData( // no message argument: a placeholder; a two-word member name in snake_case
        "public static Result<int> FindOrder(int id) { if (id == 0) { throw new TimeoutException(); } return id; }",
        "public static Result<int> FindOrder(int id) { if (id == 0) { return Error.Unavailable(\"find_order.unavailable\", \"FindOrder failed.\"); } return id; }")]
    [InlineData( // an operand that is not a new: its Message
        "public static Result<int> Find(int id) { var ex = new InvalidOperationException(\"bad\"); if (id == 0) { throw ex; } return id; }",
        "public static Result<int> Find(int id) { var ex = new InvalidOperationException(\"bad\"); if (id == 0) { return Error.Unexpected(\"find.unexpected\", ex.Message); } return id; }")]
    [InlineData( // async: Async is dropped from the code
        "public static async Task<Result<int>> FindAsync(int id) { await Task.Yield(); if (id == 0) { throw new KeyNotFoundException(\"m\"); } return id; }",
        "public static async Task<Result<int>> FindAsync(int id) { await Task.Yield(); if (id == 0) { return Error.NotFound(\"find.not_found\", \"m\"); } return id; }")]
    [InlineData( // a lambda: the code names the member it is in
        "public static Func<int, Result<int>> Build() => x => x > 0 ? x : throw new KeyNotFoundException(\"m\");",
        "public static Func<int, Result<int>> Build() => x => x > 0 ? x : Error.NotFound(\"build.not_found\", \"m\");")]
    [InlineData( // an argument without side effects is dropped
        "public static Result<int> Find(int id, Exception inner) { if (id == 0) { throw new InvalidOperationException(\"m\", inner); } return id; }",
        "public static Result<int> Find(int id, Exception inner) { if (id == 0) { return Error.Unexpected(\"find.unexpected\", \"m\"); } return id; }")]
    [InlineData( // a try whose catch cannot catch it
        "public static Result<int> Find(int id) { try { if (id == 0) { throw new KeyNotFoundException(\"m\"); } return id; } catch (OperationCanceledException) { throw; } }",
        "public static Result<int> Find(int id) { try { if (id == 0) { return Error.NotFound(\"find.not_found\", \"m\"); } return id; } catch (OperationCanceledException) { throw; } }")]
    [InlineData( // a throw expression in a switch arm of a returned switch
        "public static Result<int> Find(int id) => id switch { > 0 => id, _ => throw new KeyNotFoundException(\"m\") };",
        "public static Result<int> Find(int id) => id switch { > 0 => id, _ => Error.NotFound(\"find.not_found\", \"m\") };")]
    [InlineData( // the message comes from the message parameter, not the first string
        "public static Result<int> Find(int id) { if (id == 0) { throw new ObjectDisposedException(\"cache\", \"Cache is closed.\"); } return id; }",
        "public static Result<int> Find(int id) { if (id == 0) { return Error.Unexpected(\"find.unexpected\", \"Cache is closed.\"); } return id; }")]
    [InlineData( // no message parameter: the placeholder, not the object name
        "public static Result<int> Find(int id) { if (id == 0) { throw new ObjectDisposedException(\"cache\"); } return id; }",
        "public static Result<int> Find(int id) { if (id == 0) { return Error.Unexpected(\"find.unexpected\", \"Find failed.\"); } return id; }")]
    [InlineData( // a named message argument
        "public static Result<int> Find(int id) { if (id == 0) { throw new InvalidOperationException(message: \"m\"); } return id; }",
        "public static Result<int> Find(int id) { if (id == 0) { return Error.Unexpected(\"find.unexpected\", \"m\"); } return id; }")]
    [InlineData( // a statement without braces
        "public static Result<int> Find(int id) { if (id == 0) throw new KeyNotFoundException(\"m\"); return id; }",
        "public static Result<int> Find(int id) { if (id == 0) return Error.NotFound(\"find.not_found\", \"m\"); return id; }")]
    public async Task Throw_BecomesAReturnedError_ThatCompiles(string before, string after)
    {
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixOneAsync(new ThrowInResultMemberAnalyzer(), new ThrowInResultMemberCodeFix(), Header + before + Footer, ct);

        fixedSource.Should().Be(Header + after + Footer);
        (await CodeFixRun.CompilerProblemsAsync(fixedSource, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task Title_NamesTheErrorKind()
    {
        var offered = await CodeFixRun.OfferedAsync(
            new ThrowInResultMemberAnalyzer(),
            new ThrowInResultMemberCodeFix(),
            Header + "public static Result<int> Find(int id) => id > 0 ? id : throw new KeyNotFoundException(\"m\");" + Footer,
            TestContext.Current.CancellationToken);

        offered.Should().ContainSingle().Which.Should().Equal("Return Error.NotFound instead of throwing");
    }

    [Theory]
    [InlineData( // a local catch of the same type would have handled it
        "public static Result<int> Find(int id) { try { if (id == 0) { throw new KeyNotFoundException(\"m\"); } return id; } catch (KeyNotFoundException) { return Error.NotFound(\"a\", \"b\"); } }")]
    [InlineData( // a local catch of a base type
        "public static Result<int> Find(int id) { try { if (id == 0) { throw new KeyNotFoundException(\"m\"); } return id; } catch (SystemException) { return Error.NotFound(\"a\", \"b\"); } }")]
    [InlineData( // a local catch of a subclass (the thrown object may be one)
        "public static Result<int> Find(int id, Exception e) { try { if (id == 0) { throw e; } return id; } catch (InvalidOperationException) { return Error.NotFound(\"a\", \"b\"); } }")]
    [InlineData( // a bare catch
        "public static Result<int> Find(int id) { try { if (id == 0) { throw new KeyNotFoundException(\"m\"); } return id; } catch { return Error.NotFound(\"a\", \"b\"); } }")]
    [InlineData( // a lambda declared in the try may run there, so its throw may be caught
        "public static Result<int> Find(int id) { try { Func<int, Result<int>> f = x => x > 0 ? x : throw new KeyNotFoundException(\"m\"); return f(id); } catch (KeyNotFoundException) { return Error.NotFound(\"a\", \"b\"); } }")]
    [InlineData( // a local function declared in the try, likewise
        "public static Result<int> Find(int id) { try { Result<int> F(int x) { if (x == 0) { throw new KeyNotFoundException(\"m\"); } return x; } return F(id); } catch (Exception) { return Error.NotFound(\"a\", \"b\"); } }")]
    [InlineData( // a local function declared after the try but called inside it
        "public static Result<int> Find(int id) { try { return F(id); } catch (KeyNotFoundException) { return 0; } Result<int> F(int x) { if (x == 0) { throw new KeyNotFoundException(\"m\"); } return x; } }")]
    [InlineData( // a lambda declared before the try but called inside it
        "public static Result<int> Find(int id) { Func<int, Result<int>> f = x => x > 0 ? x : throw new KeyNotFoundException(\"m\"); try { return f(id); } catch (KeyNotFoundException) { return 0; } }")]
    [InlineData( // a generic catch type may be the thrown type
        "public static Result<int> Find<TEx>(int id) where TEx : Exception { try { if (id == 0) { throw new KeyNotFoundException(\"m\"); } return id; } catch (TEx) { return 0; } }")]
    [InlineData( // a throw expression whose value is not returned: the Error would become an ordinary value
        "public static Result<int> Find(int id) { object o = id > 0 ? id : throw new InvalidOperationException(\"m\"); return (int)o; }")]
    [InlineData( // a dropped argument with a side effect
        "public static Result<int> Find(int id) { if (id == 0) { throw new InvalidOperationException(\"m\", Inner()); } return id; } static Exception Inner() => new();")]
    [InlineData( // a dropped params argument with a side effect
        "public static Result<int> Find(int id) { if (id == 0) { throw new AppException(\"m\", Audit()); } return id; } static object Audit() => 1;")]
    [InlineData( // a dropped initializer with a side effect
        "public static Result<int> Find(int id) { if (id == 0) { throw new InvalidOperationException(\"m\") { Source = Name() }; } return id; } static string Name() => \"n\";")]
    [InlineData( // return is not allowed in finally (CS0157)
        "public static Result<int> Find(int id) { try { return id; } finally { if (id == 0) { throw new InvalidOperationException(\"m\"); } } }")]
    [InlineData( // ?? is not target-typed (CS0019)
        "public static Result<string> Name(string? s) => s ?? throw new InvalidOperationException(\"m\");")]
    public async Task NotOffered_WhereAReturnWouldChangeBehaviorOrNotCompile(string member)
    {
        var offered = await CodeFixRun.OfferedAsync(
            new ThrowInResultMemberAnalyzer(), new ThrowInResultMemberCodeFix(), Header + member + Footer, TestContext.Current.CancellationToken);

        offered.Should().NotBeEmpty("the analyzer should still report the throw").And.AllSatisfy(titles => titles.Should().BeEmpty());
    }

    [Fact]
    public async Task FixAll_FixesEveryThrowInTheDocument()
    {
        const string before = """
                              public static Result<int> Find(int id) => id > 0 ? id : throw new KeyNotFoundException("m");
                              public static Result<int> Load(int id) { if (id == 0) { throw new TimeoutException("t"); } return id; }
                              """;
        const string after = """
                             public static Result<int> Find(int id) => id > 0 ? id : Error.NotFound("find.not_found", "m");
                             public static Result<int> Load(int id) { if (id == 0) { return Error.Unavailable("load.unavailable", "t"); } return id; }
                             """;
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixAllAsync(
            new ThrowInResultMemberAnalyzer(), new ThrowInResultMemberCodeFix(), ThrowInResultMemberCodeFix.EquivalenceKey, Header + before + Footer, ct);

        fixedSource.Should().Be(Header + after + Footer);
    }

    [Fact]
    public async Task ErrorOutsideScope_IsQualified()
    {
        const string source = """
                              using System.Collections.Generic;
                              public static class Probe
                              {
                                  public static StandSure.Functional.Result<int> Find(int id) => id > 0 ? id : throw new KeyNotFoundException("m");
                              }
                              """;
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixOneAsync(new ThrowInResultMemberAnalyzer(), new ThrowInResultMemberCodeFix(), source, ct);

        fixedSource.Should().Contain("global::StandSure.Functional.Error.NotFound(\"find.not_found\", \"m\")");
        (await CodeFixRun.CompilerProblemsAsync(fixedSource, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task AMemberNamedError_IsNotUsed()
    {
        const string source = """
                              using System.Collections.Generic;
                              using StandSure.Functional;
                              public static class Probe
                              {
                                  private static int Error => 0;
                                  public static Result<int> Find(int id) { if (id == 0) { throw new KeyNotFoundException("m"); } return id; }
                              }
                              """;
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixOneAsync(new ThrowInResultMemberAnalyzer(), new ThrowInResultMemberCodeFix(), source, ct);

        fixedSource.Should().Contain("return global::StandSure.Functional.Error.NotFound(\"find.not_found\", \"m\");");
        (await CodeFixRun.CompilerProblemsAsync(fixedSource, ct)).Should().BeEmpty();
    }

    [Fact]
    public async Task ConsumersOwnError_IsNotUsed()
    {
        const string source = """
                              using System.Collections.Generic;
                              using StandSure.Functional;
                              namespace Shop
                              {
                                  public sealed class Error;
                                  public static class Probe
                                  {
                                      public static Result<int> Find(int id) { if (id == 0) { throw new KeyNotFoundException("m"); } return id; }
                                  }
                              }
                              """;
        var ct = TestContext.Current.CancellationToken;

        var fixedSource = await CodeFixRun.FixOneAsync(new ThrowInResultMemberAnalyzer(), new ThrowInResultMemberCodeFix(), source, ct);

        fixedSource.Should().Contain("return global::StandSure.Functional.Error.NotFound(\"find.not_found\", \"m\");");
        (await CodeFixRun.CompilerProblemsAsync(fixedSource, ct)).Should().BeEmpty();
    }

    [Fact]
    public void SharedNames_MatchTheAnalyzer()
    {
        new ThrowInResultMemberCodeFix().FixableDiagnosticIds.Should().Equal(Descriptors.ThrowInResultMember.Id);
        DiagnosticIds.ErrorKindProperty.Should().Be(ThrowInResultMemberAnalyzer.ErrorKindProperty);
    }

    [Theory]
    [InlineData("Find", "find")]
    [InlineData("FindOrder", "find_order")]
    [InlineData("LoadHTTPData", "load_http_data")]
    [InlineData("Get2Fa", "get2_fa")]
    [InlineData("NotFound", "not_found")]
    public void SnakeCase_SplitsWords(string name, string expected) => SnakeCase.From(name).Should().Be(expected);
}
