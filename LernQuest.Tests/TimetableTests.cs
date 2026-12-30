using System.Net;
using System.Net.Http;
using LernQuest.Core;

namespace LernQuest.Tests;

public class TimetableTests
{
    private const string Secret = "geheim-4711", Link = "https://schule.webuntis.com/WebUntis/Ical.do?token=" + Secret;

    private sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Add(request.RequestUri!);
            Assert.Equal(HttpMethod.Get, request.Method); // nur lesen
            return Task.FromResult(answer(request));
        }
    }

    private static string Cal(params string[] events) =>
        "BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + string.Concat(events.Select(e => "BEGIN:VEVENT\r\n" + e.Replace("\n", "\r\n") + "\r\nEND:VEVENT\r\n")) + "END:VCALENDAR\r\n";

    private static DateTime Local(int y, int m, int d, int h, int min) => new DateTime(y, m, d, h, min, 0, DateTimeKind.Utc).ToLocalTime();

    [Theory]
    [InlineData("http://schule.webuntis.com/ical?token=" + Secret)]
    [InlineData("https://webuntis.com.boese.example/ical?token=" + Secret)]
    [InlineData("https://boesewebuntis.com/ical?token=" + Secret)]
    [InlineData("https://schule.webuntis.com@boese.example/ical?token=" + Secret)]
    [InlineData("https://name:pw@schule.webuntis.com/ical?token=" + Secret)]
    [InlineData("https://schule.webuntis.com:8443/ical?token=" + Secret)]
    [InlineData("file:///C:/webuntis.com/" + Secret)]
    [InlineData(Secret)]
    [InlineData("")]
    public async Task UnsafeLinksAreNeverContacted(string link)
    {
        var fake = new Fake(_ => throw new InvalidOperationException());
        var error = await Assert.ThrowsAsync<UntisException>(() => new UntisClient(fake).LoadAsync(link));
        Assert.Empty(fake.Asked);
        Assert.DoesNotContain(Secret, error.Message);
    }

    [Fact]
    public async Task WebcalBecomesHttps()
    {
        var fake = new Fake(_ => new(HttpStatusCode.OK) { Content = new StringContent(Cal("DTSTART:20270111T070000Z\nDTEND:20270111T075000Z\nSUMMARY:M")) });
        var lessons = await new UntisClient(fake).LoadAsync(" webcal://schule.webuntis.com/ical?token=1 ");
        Assert.Equal("https://schule.webuntis.com/ical?token=1", Assert.Single(fake.Asked).ToString());
        Assert.Equal(new Lesson(Local(2027, 1, 11, 7, 0), Local(2027, 1, 11, 7, 50), "M"), Assert.Single(lessons));
    }

    [Theory]
    [InlineData("https://boese.example/")]
    [InlineData("http://schule.webuntis.com/ical")]
    public async Task ForeignRedirectsAreNotFollowed(string target)
    {
        var fake = new Fake(_ => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri(target) } });
        await Assert.ThrowsAsync<UntisException>(() => new UntisClient(fake).LoadAsync(Link));
        Assert.Single(fake.Asked);
    }

    [Fact]
    public async Task ErrorsNeverShowTheLink()
    {
        Func<HttpRequestMessage, HttpResponseMessage>[] answers =
        [
            r => throw new HttpRequestException("Fehler bei " + r.RequestUri),
            r => throw new HttpRequestException(HttpRequestError.SecureConnectionError, "Fehler bei " + r.RequestUri),
            r => throw new TaskCanceledException("Fehler bei " + r.RequestUri),
            _ => new(HttpStatusCode.Forbidden), _ => new(HttpStatusCode.InternalServerError),
            _ => new(HttpStatusCode.OK) { Content = new StringContent("<html>Login</html>") },
            _ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[6 * 1024 * 1024]) },
            r => new(HttpStatusCode.Redirect) { Headers = { Location = r.RequestUri } } // Schleife
        ];
        foreach (var answer in answers)
        {
            var error = await Assert.ThrowsAsync<UntisException>(() => new UntisClient(new Fake(answer)).LoadAsync(Link));
            Assert.DoesNotContain(Secret, error.ToString());
        }
    }

    [Fact]
    public void ReadsFoldedAndEscapedText()
    {
        var lesson = Assert.Single(Ical.Parse(Cal("DTSTART;TZID=\"Europe/Vienna\":20270111T080000\nDTEND;TZID=Europe/Vienna:20270111T085000\nSUMMARY:Bio\n logie\\, 4A\nLOCATION:R\\n12\nDESCRIPTION:Schular\n beit\nBEGIN:VALARM\nDESCRIPTION:Alarm\nEND:VALARM")));
        Assert.Equal(("Biologie, 4A", "R 12", "Schularbeit", true), (lesson.Name, lesson.Room, lesson.Info, lesson.LooksLikeExam));
        Assert.Equal((Local(2027, 1, 11, 7, 0), Local(2027, 1, 11, 7, 50)), (lesson.Start, lesson.End));
    }

    [Theory]
    [InlineData("Mathe", false)] [InlineData("Protestantische Religion", false)] [InlineData("Test Englisch", true)] [InlineData("Matheklausur", true)]
    public void RecognizesExams(string name, bool exam) => Assert.Equal(exam, new Lesson(default, default, name).LooksLikeExam);

    [Fact]
    public void ExpandsSeries()
    {
        var lessons = Ical.Parse(Cal(
            "UID:1\nDTSTART:20270111T080000\nDTEND:20270111T085000\nSUMMARY:M\nRRULE:FREQ=WEEKLY;COUNT=5;BYDAY=MO,WE\nEXDATE:20270113T080000",
            "UID:1\nRECURRENCE-ID:20270118T080000\nDTSTART:20270119T100000\nDTEND:20270119T105000\nSUMMARY:M",
            "UID:2\nDTSTART;VALUE=DATE:20270201\nDTEND;VALUE=DATE:20270207\nSUMMARY:Ferien"));
        Assert.Equal([(11, 8), (19, 10), (20, 8), (25, 8)], lessons.Where(l => !l.AllDay).Select(l => (l.Start.Day, l.Start.Hour)));
        Assert.Equal(6, (Assert.Single(lessons, l => l.AllDay) is var f ? f.End - f.Start : default).TotalDays);
    }

    [Fact]
    public void HostileCalendarsStayHarmless()
    {
        var lessons = Ical.Parse(Cal("DTSTART:kaputt\nSUMMARY:A", "DTSTART:20270111T080000\nDTEND:20260111T080000\nSUMMARY:B",
            "DTSTART:20270111T080000\nSUMMARY:" + new string('x', 5000), "DTSTART:20270111T080000\nSUMMARY:C\nRRULE:FREQ=DAILY;INTERVAL=-5"));
        Assert.True(lessons.Count <= 402);
        Assert.All(lessons, l => Assert.True(l.Name.Length <= 200));
        Assert.True(Ical.Parse(Cal([.. Enumerable.Repeat("DTSTART:20270111T080000\nSUMMARY:C\nRRULE:FREQ=DAILY", 60)])).Count <= 10_000);
    }
}
