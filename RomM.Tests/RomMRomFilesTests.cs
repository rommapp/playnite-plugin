using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RomM.Games;
using Xunit;

namespace RomM.Tests
{
    public class RomMRomFilesTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

        public RomMRomFilesTests()
        {
            Directory.CreateDirectory(Path.Combine(_dir, "disc2"));
            foreach (var file in new[] { "game.iso", "game.m3u", "readme.txt", "default", Path.Combine("disc2", "content") })
                File.WriteAllText(Path.Combine(_dir, file), "");
        }

        public void Dispose() => Directory.Delete(_dir, true);

        private string[] Find(params string[] types) =>
            RomMRomFiles.Find(_dir, types.ToList())
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();

        [Fact]
        public void None_matches_only_files_without_an_extension()
        {
            Assert.Equal(new[] { "content", "default" }, Find("<none>"));
        }

        [Fact]
        public void None_combines_with_ordinary_extensions()
        {
            // The shape of the built-in Xenia profiles.
            Assert.Equal(new[] { "content", "default", "game.iso" }, Find("iso", "xex", "<none>"));
        }

        [Fact]
        public void Ordinary_extensions_leave_extensionless_files_out()
        {
            Assert.Equal(new[] { "game.iso", "game.m3u" }, Find("iso", "m3u"));
        }

        [Fact]
        public void No_supported_types_returns_every_file()
        {
            Assert.Equal(5, Find().Length);
            Assert.Equal(5, RomMRomFiles.Find(_dir, null).Length);
        }

        [Fact]
        public void Traversal_in_a_file_type_is_rejected()
        {
            Assert.Throws<ArgumentException>(() => RomMRomFiles.Find(_dir, new List<string> { "../iso" }));
        }
    }
}
