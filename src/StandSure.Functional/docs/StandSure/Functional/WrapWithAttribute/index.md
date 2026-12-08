#### [StandSure\.Functional](../../../index.md 'index')
### [StandSure\.Functional](../index.md 'StandSure\.Functional')

## WrapWithAttribute Class

Wraps a [partial](https://docs.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/partial 'https://docs\.microsoft\.com/en\-us/dotnet/csharp/language\-reference/keywords/partial') method in a call to wrapper, at compile time\. The package's
generator writes the method's body, which calls the wrapper's static `Invoke` method around the real body,
written as `<Name>Core` \(`PlaceAsync` becomes `PlaceCoreAsync`\)\.

```csharp
public sealed class WrapWithAttribute : System.Attribute
```

Inheritance [System\.Object](https://learn.microsoft.com/en-us/dotnet/api/system.object 'System\.Object') → [System\.Attribute](https://learn.microsoft.com/en-us/dotnet/api/system.attribute 'System\.Attribute') → WrapWithAttribute

### Remarks

The wrapper contract is
            `static TResult Invoke<TState, TResult>(TState state, Func<TState, TResult> next, string member)`:
            call `next(state)` to run the body; `member` is `"Type.Method"`. Every caller goes through the wrapper,
            from any project, with no reflection and no closure.

A method returning `Task<T>` calls
            `static Task<TResult> InvokeAsync<TState, TResult>(TState state, Func<TState, Task<TResult>> next, string member)`
            instead, which awaits `next(state)`. The generated method is not [async](https://docs.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/async 'https://docs\.microsoft\.com/en\-us/dotnet/csharp/language\-reference/keywords/async'); it returns the
            wrapper's task.

The attribute is a build-time marker: it is not emitted into compiled metadata. Misuse is reported as SSF3001
            to SSF3003.

| Constructors | |
| :--- | :--- |
| [WrapWithAttribute\(Type\)](WrapWithAttribute(Type).md 'StandSure\.Functional\.WrapWithAttribute\.WrapWithAttribute\(System\.Type\)') | Wraps a [partial](https://docs.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/partial 'https://docs\.microsoft\.com/en\-us/dotnet/csharp/language\-reference/keywords/partial') method in a call to [wrapper](WrapWithAttribute(Type).md#StandSure.Functional.WrapWithAttribute.WrapWithAttribute(System.Type).wrapper 'StandSure\.Functional\.WrapWithAttribute\.WrapWithAttribute\(System\.Type\)\.wrapper'), at compile time\. The package's generator writes the method's body, which calls the wrapper's static `Invoke` method around the real body, written as `<Name>Core` \(`PlaceAsync` becomes `PlaceCoreAsync`\)\. |

| Properties | |
| :--- | :--- |
| [Wrapper](Wrapper.md 'StandSure\.Functional\.WrapWithAttribute\.Wrapper') | Gets the type whose static `Invoke` \(or `InvokeAsync`\) method wraps each call\. |
