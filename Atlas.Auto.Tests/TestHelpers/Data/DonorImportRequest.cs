namespace Atlas.Auto.Tests.TestHelpers.Data;

internal class DonorImportRequest
{
    public string FileName { get; set; } = string.Empty;

    /// <summary>
    /// Uploaded as JSON, properties in the order they are declared: a <see cref="DonorImportFile"/>,
    /// or an anonymous object for a file with a broken structure.
    /// </summary>
    public object FileContents { get; set; } = new DonorImportFile();

    /// <summary>
    /// Test machine time just before the file was uploaded.
    /// </summary>
    public DateTimeOffset UploadedAt { get; set; }
}
