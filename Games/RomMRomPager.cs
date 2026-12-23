using System;
using System.Collections.Generic;
using System.Threading;
using RomM.Models.RomM.Rom;

namespace RomM.Games
{
    internal static class RomMRomPager
    {
        /// <summary>
        /// Every ROM from <paramref name="fetchPage"/>, which is given the offset to read from. A failed
        /// or cancelled page throws, because the importer removes games missing from a partial list.
        /// </summary>
        public static List<RomMRom> FetchAll(Func<int, List<RomMRom>> fetchPage, int pageSize, CancellationToken ct)
        {
            var all = new List<RomMRom>();
            while (true)
            {
                ct.ThrowIfCancellationRequested();

                List<RomMRom> page = fetchPage(all.Count);
                all.AddRange(page);

                if (page.Count < pageSize)
                    return all;
            }
        }
    }
}
