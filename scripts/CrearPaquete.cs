#:property PublishAot=false
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

var root = args[0];
var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
    .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
    .Order(StringComparer.Ordinal)
    .ToArray();

const string manifest = "MANIFEST.sha256";
var hashes = new StringBuilder();
foreach (var name in files)
{
    using var input = File.OpenRead(Path.Combine(root, name));
    hashes.Append(Convert.ToHexString(SHA256.HashData(input))).Append("  ").Append(name).Append('\n');
}
File.WriteAllText(Path.Combine(root, manifest), hashes.ToString());

using var archive = ZipFile.Open(args[1], ZipArchiveMode.Create);
foreach (var name in files.Prepend(manifest))
{
    var entry = archive.CreateEntry(name, CompressionLevel.SmallestSize);
    entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    entry.ExternalAttributes = 0;
    using var input = File.OpenRead(Path.Combine(root, name));
    using var output = entry.Open();
    input.CopyTo(output);
}
