using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using RomM.Games;
using RomM.Models.RomM.Rom;
using Xunit;

namespace RomM.Tests
{
    public class RomMRomPagerTests
    {
        private const int PageSize = 2;

        private readonly List<int> _offsets = new List<int>();

        private List<RomMRom> Page(int offset, int count)
        {
            _offsets.Add(offset);
            return Enumerable.Range(offset, count).Select(id => new RomMRom { Id = id }).ToList();
        }

        [Fact]
        public void Pages_are_joined_until_a_short_one()
        {
            var roms = RomMRomPager.FetchAll(
                offset => Page(offset, offset < 4 ? PageSize : 1), PageSize, CancellationToken.None);

            Assert.Equal(new[] { 0, 1, 2, 3, 4 }, roms.Select(r => r.Id));
            Assert.Equal(new[] { 0, 2, 4 }, _offsets);
        }

        [Fact]
        public void Failed_later_page_throws_instead_of_returning_the_earlier_ones()
        {
            Assert.Throws<HttpRequestException>(() => RomMRomPager.FetchAll(
                offset => offset == 0 ? Page(offset, PageSize) : throw new HttpRequestException(),
                PageSize, CancellationToken.None));
            Assert.Equal(new[] { 0 }, _offsets);
        }

        [Fact]
        public void Cancelling_between_pages_throws_instead_of_returning_the_earlier_ones()
        {
            using (var cts = new CancellationTokenSource())
            {
                Assert.Throws<OperationCanceledException>(() => RomMRomPager.FetchAll(offset =>
                {
                    cts.Cancel();
                    return Page(offset, PageSize);
                }, PageSize, cts.Token));
            }
            Assert.Equal(new[] { 0 }, _offsets);
        }
    }
}
