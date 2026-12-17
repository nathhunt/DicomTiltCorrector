using itk.simple;

namespace DicomTiltCorrector.Tests.Support;

/// <summary>
/// A test that runs SimpleITK's native library. Skipped where the library can't be loaded (the
/// repository holds the Windows build only) unless DICOMTILTCORRECTOR_REQUIRE_SIMPLEITK=1, as set
/// in CI, which turns a missing library into a failure instead of a quiet skip.
/// </summary>
public sealed class SimpleItkFactAttribute : FactAttribute
{
    public SimpleItkFactAttribute()
    {
        if (!SimpleItk.Available && Environment.GetEnvironmentVariable("DICOMTILTCORRECTOR_REQUIRE_SIMPLEITK") != "1")
            Skip = "SimpleITK's native library could not be loaded here: " + SimpleItk.LoadError;
    }
}

/// <summary>A <see cref="SimpleItkFactAttribute"/> theory.</summary>
public sealed class SimpleItkTheoryAttribute : TheoryAttribute
{
    public SimpleItkTheoryAttribute()
    {
        if (!SimpleItk.Available && Environment.GetEnvironmentVariable("DICOMTILTCORRECTOR_REQUIRE_SIMPLEITK") != "1")
            Skip = "SimpleITK's native library could not be loaded here: " + SimpleItk.LoadError;
    }
}

public static class SimpleItk
{
    static readonly Lazy<string?> Error = new(() =>
    {
        try
        {
            using var img = new Image(2, 2, PixelIDValueEnum.sitkFloat32);
            return null;
        }
        catch (Exception ex)
        {
            return (ex.InnerException ?? ex).Message;
        }
    });

    public static bool Available => Error.Value == null;
    public static string LoadError => Error.Value ?? "";
}
