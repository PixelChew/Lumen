namespace Lumen.Meross;

public enum MerossProblem { NotSignedIn, SignInExpired, NoConnection, NoAnswer, Refused, UnknownBulb }

/// <summary>
/// A problem talking to Meross. The wording is fixed for each problem and the original
/// error is not attached, so nothing secret can travel inside it.
/// </summary>
public sealed class MerossException(MerossProblem problem) : Exception(Describe(problem))
{
    public MerossProblem Problem { get; } = problem;

    internal static string Describe(MerossProblem problem) => problem switch
    {
        MerossProblem.NotSignedIn => "Not signed in to Meross.",
        MerossProblem.SignInExpired => "The Meross sign in has expired.",
        MerossProblem.NoConnection => "No connection to Meross.",
        MerossProblem.NoAnswer => "The bulb did not answer.",
        MerossProblem.Refused => "Meross refused the request.",
        MerossProblem.UnknownBulb => "This bulb is not on the account.",
        _ => "Something went wrong with Meross.",
    };
}
