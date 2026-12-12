namespace Scaffss;

/// <summary>An expected build failure; the message is shown to the user.</summary>
public sealed class BuildException : Exception
{
    public BuildException(string message) : base(message)
    {
    }

    public BuildException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
