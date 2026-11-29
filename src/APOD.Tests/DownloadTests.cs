using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using APOD.Core;
using Xunit;
using Xunit.Abstractions;

namespace APOD.Tests
{
    public class DownloadTests
    {
        private const string ImageUrl = "https://assets.science.nasa.gov/content/dam/science/cds/apod/apod/2026/august/MeteorGecko_Burnett_4944.jpg";
        private static readonly DateTime ImageDate = new DateTime(2026, 8, 3);
        private static readonly DateTime VideoDate = new DateTime(2026, 9, 9);
        private const int Iterations = 1;
        private const int ParallelConnections = 4; //Por cortesia al servidor, mejor dejarlo en un equilibro.

        private readonly ITestOutputHelper _output;
        private readonly ApodService _service = new ApodService(new TestLogger());

        public DownloadTests(ITestOutputHelper output)
        {
            _output = output;
        }

        [Fact]
        public async Task Page_ExposesDistinctFullResAndPreviewUrls()
        {
            using var client = new HttpClient();
            string pageUrl = await _service.GetAPODPageURL(client, ImageDate);
            HtmlAgilityPack.HtmlDocument page = await _service.GetHTMLDocument(client, pageUrl);

            string fullResUrl = _service.GetImageURLFromAPOD(page);
            string previewUrl = _service.GetImagePreviewURLFromAPOD(page);

            _output.WriteLine($"Página:   {pageUrl}");
            _output.WriteLine($"Full-res: {fullResUrl}");
            _output.WriteLine($"Preview:  {previewUrl}");

            Assert.Equal(ImageUrl, fullResUrl);
            Assert.True(ApodService.IsValidURL(previewUrl));
            Assert.NotEqual(fullResUrl, previewUrl);
            Assert.True(_service.HasImage(page));
            Assert.Equal("Vaporizing Meteor Photobombs the Lacerta Nebula", _service.GetImageTitleFromAPOD(page).InnerText.Trim());
            Assert.StartsWith("Explanation:", _service.GetImageDescriptionFromAPOD(page).InnerText.Trim());
        }

        [Fact]
        public async Task MainPage_ExposesImageOrVideo()
        {
            using var client = new HttpClient();
            HtmlAgilityPack.HtmlDocument page = await _service.GetHTMLDocument(client, _service.GetAPODMainPageURL());

            _output.WriteLine($"Título: {_service.GetImageTitleFromAPOD(page).InnerText.Trim()}");
            Assert.NotNull(_service.GetImageDescriptionFromAPOD(page));
        }

        [Fact]
        public async Task VideoPage_HasNoImage()
        {
            using var client = new HttpClient();
            string pageUrl = await _service.GetAPODPageURL(client, VideoDate);
            HtmlAgilityPack.HtmlDocument page = await _service.GetHTMLDocument(client, pageUrl);

            Assert.False(_service.HasImage(page));
            Assert.NotNull(_service.GetImageTitleFromAPOD(page));
        }

        [Fact]
        public async Task FirstApod_ResolvesPage()
        {
            using var client = new HttpClient();
            string pageUrl = await _service.GetAPODPageURL(client, ApodService.APOD_MIN_DATE);
            HtmlAgilityPack.HtmlDocument page = await _service.GetHTMLDocument(client, pageUrl);

            string fullResUrl = _service.GetImageURLFromAPOD(page);
            _output.WriteLine($"Página:   {pageUrl}");
            _output.WriteLine($"Full-res: {fullResUrl}");
            Assert.Contains("apod-1995-june-16-", pageUrl);
            Assert.True(ApodService.IsValidURL(fullResUrl));
        }

        [Fact]
        public async Task Entries_ListTitlesByDay()
        {
            using var client = new HttpClient();
            var entries = await _service.GetAPODEntries(client, new DateTime(2026, 8, 1), new DateTime(2026, 8, 31));

            Assert.Equal(31, entries.Count);
            Assert.Equal(entries.OrderBy(e => e.Date), entries);
            var entry = Assert.Single(entries, e => e.Date == ImageDate);
            Assert.Equal("Vaporizing Meteor Photobombs the Lacerta Nebula", entry.Title);
            Assert.Contains("apod-2026-august-3-", entry.Link);
        }

        [Fact]
        public async Task Entries_IncludeBothEnds()
        {
            using var client = new HttpClient();
            var entries = await _service.GetAPODEntries(client, ImageDate.AddDays(-1), ImageDate.AddDays(1));

            Assert.Equal(new[] { 2, 3, 4 }, entries.Select(e => e.Date.Day));
        }

        [Fact]
        public async Task Entries_SkipDaysWithoutApod()
        {
            // Al principio APOD no se publicaba a diario: tras la primera no hubo otra hasta el 20/06/1995.
            using var client = new HttpClient();
            var entries = await _service.GetAPODEntries(client, ApodService.APOD_MIN_DATE, ApodService.APOD_MIN_DATE.AddDays(2));

            Assert.Equal(ApodService.APOD_MIN_DATE, Assert.Single(entries).Date);
        }

        [Fact]
        public async Task Search_FindsByTitle()
        {
            using var client = new HttpClient();
            var page = await _service.SearchAPODEntries(client, "Lacerta Nebula");

            _output.WriteLine($"Resultados: {page.Total}");
            Assert.Contains(page.Entries, e => e.Date == ImageDate && e.Title == "Vaporizing Meteor Photobombs the Lacerta Nebula");
            Assert.Equal(page.Entries.OrderByDescending(e => e.Date), page.Entries);
        }

        [Fact]
        public async Task Search_PagesDoNotOverlap()
        {
            using var client = new HttpClient();
            var first = await _service.SearchAPODEntries(client, "horsehead", page: 1, perPage: 5);
            var second = await _service.SearchAPODEntries(client, "horsehead", page: 2, perPage: 5);

            Assert.True(first.TotalPages >= 2);
            Assert.Equal(first.Total, second.Total);
            Assert.True(first.Entries.Min(e => e.Date) > second.Entries.Max(e => e.Date));
        }

        [Fact]
        public async Task Search_RejectsEmptyQuery()
        {
            using var client = new HttpClient();
            await Assert.ThrowsAsync<ArgumentException>(() => _service.SearchAPODEntries(client, "  "));
        }

        [Theory]
        [InlineData("APOD: 2026 November 2 &#8211; A Long Cloud on Mars", "A Long Cloud on Mars")]
        [InlineData("APOD: 2026 November 1 \u2013 Colors of the Moon", "Colors of the Moon")]
        [InlineData("APOD: 1995 June 28 &#8211; The Cat&#8217;s Eye Nebula", "The Cat\u2019s Eye Nebula")]
        [InlineData("Título sin prefijo", "Título sin prefijo")]
        public void CleanTitle_RemovesApodPrefix(string rendered, string expected)
        {
            Assert.Equal(expected, ApodService.CleanAPODTitle(rendered));
        }

        [Fact]
        public async Task BothMethods_ProduceSameBytes()
        {
            using var client = new HttpClient();
            _output.WriteLine($"Imagen: {ImageUrl}");

            byte[] sequential = await _service.DownloadImageToBytes(client, ImageUrl);
            byte[] parallel = await _service.DownloadImageParallelToBytes(client, ImageUrl, maxConnections: ParallelConnections);

            Assert.NotNull(sequential);
            Assert.NotNull(parallel);
            Assert.Equal(sequential.Length, parallel.Length);
            Assert.Equal(sequential, parallel);
            _output.WriteLine($"Tamaño: {sequential.Length} bytes");
        }

        [Fact]
        public async Task Benchmark_SequentialVsParallel()
        {
            using var client = new HttpClient();
            _output.WriteLine($"Imagen: {ImageUrl}");

            var sequentialTimes = new List<TimeSpan>();
            var parallelTimes = new List<TimeSpan>();

            for (int i = 0; i < Iterations; i++)
            {
                sequentialTimes.Add(await TimeAsync(() => _service.DownloadImageToBytes(client, ImageUrl)));
            }

            for (int i = 0; i < Iterations; i++)
            {
                parallelTimes.Add(await TimeAsync(() => _service.DownloadImageParallelToBytes(client, ImageUrl, maxConnections: ParallelConnections)));
            }

            _output.WriteLine("Secuencial (s): " + string.Join(", ", sequentialTimes.Select(t => t.TotalSeconds.ToString("F2"))));
            _output.WriteLine("Paralela (s):   " + string.Join(", ", parallelTimes.Select(t => t.TotalSeconds.ToString("F2"))));
            _output.WriteLine($"Mejor secuencial: {sequentialTimes.Min().TotalSeconds:F2}s | Mejor paralela: {parallelTimes.Min().TotalSeconds:F2}s");
        }

        private static async Task<TimeSpan> TimeAsync(Func<Task> action)
        {
            var stopwatch = Stopwatch.StartNew();
            await action();
            stopwatch.Stop();
            return stopwatch.Elapsed;
        }

        private class TestLogger : ILog
        {
            public void Info(string message) { }
            public void Error(string message) { }
            public void Line(string message) { }
        }
    }
}
