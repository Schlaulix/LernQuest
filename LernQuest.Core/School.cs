namespace LernQuest.Core;

public sealed class Subject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public int ColorIndex { get; set; }
    /// <summary>Name in WebUntis, damit die Zuordnung auch nach dem Umbenennen stimmt.</summary>
    public string? UntisName { get; set; }
}

public sealed class Topic
{
    public string Name { get; set; } = "";
    public bool Done { get; set; }
}

public sealed class Exam
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubjectId { get; set; }
    public string Title { get; set; } = "";
    public DateOnly Date { get; set; }
    public List<Topic> Topics { get; set; } = [];

    public int DaysUntil(DateOnly today) => Date.DayNumber - today.DayNumber;
}

public sealed class GradeEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SubjectId { get; set; }
    /// <summary>Gesetzt, wenn die Note zu einer Arbeit aus dem Kalender gehört.</summary>
    public Guid? ExamId { get; set; }
    public string Title { get; set; } = "";
    public DateOnly Date { get; set; }
    public SchoolSystem System { get; set; }
    public double Value { get; set; }
    public double Weight { get; set; } = 1;
    public double? Points { get; set; }
    public double? MaxPoints { get; set; }

    public double? Percent => Points is { } p && MaxPoints is > 0 and { } max ? p / max * 100 : null;
}

public sealed class SchoolData
{
    public SchoolSystem? System { get; set; }
    public List<Subject> Subjects { get; set; } = [];
    public List<Exam> Exams { get; set; } = [];
    public List<GradeEntry> Grades { get; set; } = [];

    public Subject? SubjectOf(Guid id) => Subjects.FirstOrDefault(s => s.Id == id);
    public GradeEntry? ResultOf(Exam exam) => Grades.FirstOrDefault(g => g.ExamId == exam.Id);

    public bool SubjectNameTaken(string name, Guid? except = null) =>
        Subjects.Any(s => s.Id != except && string.Equals(s.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    public Subject AddSubject(string name, int colorCount)
    {
        var free = Enumerable.Range(0, colorCount).Where(i => Subjects.All(s => s.ColorIndex != i)).ToList();
        var subject = new Subject { Name = name.Trim(), ColorIndex = free.Count > 0 ? free[0] : Subjects.Count % colorCount };
        Subjects.Add(subject);
        return subject;
    }

    public void RemoveSubject(Guid id)
    {
        Subjects.RemoveAll(s => s.Id == id);
        Exams.RemoveAll(e => e.SubjectId == id);
        Grades.RemoveAll(g => g.SubjectId == id);
    }

    public void SaveExam(Exam exam)
    {
        var i = Exams.FindIndex(e => e.Id == exam.Id);
        if (i < 0) Exams.Add(exam); else Exams[i] = exam;
        // Die Note zieht mit, wenn sich Fach, Titel oder Datum der Arbeit ändern.
        if (ResultOf(exam) is { } g) (g.SubjectId, g.Title, g.Date) = (exam.SubjectId, exam.Title, exam.Date);
    }

    public void RemoveExam(Guid id)
    {
        Exams.RemoveAll(e => e.Id == id);
        Grades.RemoveAll(g => g.ExamId == id);
    }

    public void SaveGrade(GradeEntry grade)
    {
        var i = Grades.FindIndex(g => g.Id == grade.Id);
        if (i < 0) Grades.Add(grade); else Grades[i] = grade;
    }

    /// <summary>Kommende Arbeiten und vergangene, bei denen die Note noch fehlt.</summary>
    public IEnumerable<Exam> OpenExams(DateOnly today) =>
        Exams.Where(e => e.Date >= today || ResultOf(e) is null).OrderBy(e => e.Date);

    /// <summary>Gewichteter Schnitt. Noten aus einem anderen Schulsystem zählen nicht mit.</summary>
    public double? Average(Guid subjectId, SchoolSystem system)
    {
        var grades = Grades.Where(g => g.SubjectId == subjectId && g.System == system && g.Weight > 0).ToList();
        return grades.Count == 0 ? null : grades.Sum(g => g.Value * g.Weight) / grades.Sum(g => g.Weight);
    }

    /// <summary>Mittel der Fachschnitte, jedes Fach zählt gleich viel.</summary>
    public double? OverallAverage(SchoolSystem system)
    {
        var averages = Subjects.Select(s => Average(s.Id, system)).OfType<double>().ToList();
        return averages.Count == 0 ? null : averages.Average();
    }
}
