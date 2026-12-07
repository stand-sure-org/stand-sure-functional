namespace StandSure.Functional.Analyzers;

/// <summary>What the shared <c>[WrapWith]</c> check decided about one method.</summary>
internal enum WrapTargetStatus
{
    /// <summary>The generator writes the wrapper.</summary>
    Eligible,

    /// <summary>The attribute's argument is missing or does not bind: the compiler already reports it.</summary>
    Invalid,

    /// <summary>SSF3001: no body method with the expected name and signature.</summary>
    MissingCore,

    /// <summary>SSF3002: a shape v1 does not support.</summary>
    Unsupported,

    /// <summary>SSF3003: the method or a containing type is not a partial declaration without a body.</summary>
    NotPartial,
}
