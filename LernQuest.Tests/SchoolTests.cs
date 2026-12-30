using System.Text.Json;
using LernQuest.Core;

namespace LernQuest.Tests;

public class SchoolTests
{
    private const SchoolSystem At = SchoolSystem.Oesterreich, De = SchoolSystem.DeutschlandNoten;
    private static readonly DateOnly Today = new(2027, 1, 10);

    private static GradeEntry G(Subject s, double v, double w = 1, SchoolSystem sys = At) =>
        new() { SubjectId = s.Id, Value = v, Weight = w, System = sys };

    [Fact]
    public void ScalesHaveTheRightRange()
    {
        Assert.Equal([1, 2, 3, 4, 5], GradeScale.For(At).Options.Select(o => o.Value));
        Assert.Equal(16, GradeScale.For(SchoolSystem.DeutschlandPunkte).Options.Count);
        var de = GradeScale.For(De);
        Assert.Equal(16, de.Options.Count);
        Assert.Equal("2-", de.Find(2.3)!.Short);
        Assert.Equal("6", de.Options[^1].Short);
    }

    [Fact]
    public void AverageIsWeightedAndIgnoresOtherSystems()
    {
        var d = new SchoolData();
        var m = d.AddSubject("Mathe", 8);
        d.SaveGrade(G(m, 1, 2));
        d.SaveGrade(G(m, 4));
        d.SaveGrade(G(m, 6, 1, De));
        Assert.Equal(2, d.Average(m.Id, At));
        Assert.Null(d.Average(m.Id, SchoolSystem.DeutschlandPunkte));
        Assert.Equal("Ø 2,00", GradeScale.For(At).FormatAverage(2));
    }

    [Fact]
    public void OverallCountsEachSubjectOnceAndSkipsEmpty()
    {
        var d = new SchoolData();
        var a = d.AddSubject("A", 8); var b = d.AddSubject("B", 8); d.AddSubject("C", 8);
        d.SaveGrade(G(a, 1)); d.SaveGrade(G(a, 1)); d.SaveGrade(G(b, 3));
        Assert.Equal(2, d.OverallAverage(At));
    }

    [Fact]
    public void RemovingSubjectRemovesItsExamsAndGradesOnly()
    {
        var d = new SchoolData();
        var a = d.AddSubject("A", 8); var b = d.AddSubject("B", 8);
        d.SaveExam(new Exam { SubjectId = a.Id }); d.SaveExam(new Exam { SubjectId = b.Id });
        d.SaveGrade(G(a, 1)); d.SaveGrade(G(b, 1));
        d.RemoveSubject(a.Id);
        Assert.Equal(b.Id, Assert.Single(d.Exams).SubjectId);
        Assert.Equal(b.Id, Assert.Single(d.Grades).SubjectId);
    }

    [Fact]
    public void ResultFollowsExamAndIsRemovedWithIt()
    {
        var d = new SchoolData();
        var a = d.AddSubject("A", 8); var b = d.AddSubject("B", 8);
        var e = new Exam { SubjectId = a.Id, Title = "SA", Date = Today };
        d.SaveExam(e);
        d.SaveGrade(new GradeEntry { ExamId = e.Id, SubjectId = a.Id, Value = 2 });
        d.SaveExam(new Exam { Id = e.Id, SubjectId = b.Id, Title = "Neu", Date = Today.AddDays(1) });
        Assert.Single(d.Exams);
        Assert.Equal((b.Id, "Neu", Today.AddDays(1)), (d.Grades[0].SubjectId, d.Grades[0].Title, d.Grades[0].Date));
        d.RemoveExam(e.Id);
        Assert.Empty(d.Grades);
    }

    [Fact]
    public void OpenExamsKeepPastOnesUntilGraded()
    {
        var d = new SchoolData();
        var past = new Exam { Date = Today.AddDays(-3) }; var next = new Exam { Date = Today.AddDays(5) };
        d.SaveExam(next); d.SaveExam(past);
        Assert.Equal([past, next], d.OpenExams(Today));
        d.SaveGrade(new GradeEntry { ExamId = past.Id });
        Assert.Equal([next], d.OpenExams(Today));
        Assert.Equal(5, next.DaysUntil(Today));
    }

    [Fact]
    public void SubjectNamesAndColors()
    {
        var d = new SchoolData();
        var m = d.AddSubject(" Mathe ", 2); var e = d.AddSubject("Englisch", 2);
        Assert.Equal("Mathe", m.Name);
        Assert.NotEqual(m.ColorIndex, e.ColorIndex);
        Assert.True(d.SubjectNameTaken("mathe"));
        Assert.False(d.SubjectNameTaken("mathe", m.Id));
        Assert.InRange(d.AddSubject("Bio", 2).ColorIndex, 0, 1);
    }

    [Fact]
    public void SurvivesJson()
    {
        var d = new SchoolData { System = De };
        var s = d.AddSubject("A", 8);
        d.SaveExam(new Exam { SubjectId = s.Id, Date = Today, Topics = [new Topic { Name = "T", Done = true }] });
        d.SaveGrade(new GradeEntry { SubjectId = s.Id, System = De, Value = 1.7, Points = 40, MaxPoints = 50 });
        var json = JsonSerializer.Serialize(d);
        Assert.Contains("DeutschlandNoten", json);
        var r = JsonSerializer.Deserialize<SchoolData>(json)!;
        Assert.Equal(Today, r.Exams[0].Date);
        Assert.True(r.Exams[0].Topics[0].Done);
        Assert.Equal(80, r.Grades[0].Percent);
        Assert.Equal(1.7, r.Average(s.Id, De));
    }
}
