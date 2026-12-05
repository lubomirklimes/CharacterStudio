using System.Text;
using CharacterRuntime.Script;

namespace CharacterStudio.App.Tests;

/// <summary>Scripts shared by the editor, analysis, outline and completion tests. A '|' in a template marks the caret.</summary>
internal static class EditorTestScripts
{
    public const string Sample = """
        Version 1.0
        ' Sample used by the editor tests.
        Type Point
            X As Double
            Y As Double
        End Type

        Event Done(ByVal Code As Long)
        Dim Owl As Character
        Dim Fox As Character
        Dim Bat As Character
        Dim Pos As Point
        Const Greeting As String = "Hi"

        Public Sub Main(Optional ByVal count As Long = 1)
            Dim local1 As Long
            On Error GoTo Handler
            Set Owl = LoadCharacter("owl")
            Set Fox = HostCharacter("fox")
            Owl.Show
            Owl.Play "Wave"
            Pos.X = Twice(count)
            local1 = Len(Greeting)
            If local1 > 1 Then
                Owl.Speak Greeting
            End If
            With Owl
                .Play "Greet"
            End With
            RaiseEvent Done(local1)
            Exit Sub
        Handler:
            Resume Next
        End Sub

        Private Function Twice(ByVal v As Long) As Long
            Twice = v * 2
        End Function

        Public Sub Other()
            Dim other1 As String
            other1 = "x"
        End Sub
        """;

    /// <summary>Splits a template at its '|' into text and caret offset.</summary>
    public static (string Text, int Caret) Caret(string template)
    {
        int caret = template.IndexOf('|');
        if (caret < 0) throw new ArgumentException("No caret marker.", nameof(template));
        return (template.Remove(caret, 1), caret);
    }

    /// <summary><see cref="Sample"/> with <paramref name="line"/> inserted before the line <c>    Exit Sub</c> of Main.</summary>
    public static (string Text, int Caret) InMain(string line) => Caret(Sample.Replace("    Exit Sub\n", "    " + line + "\n    Exit Sub\n").Replace("    Exit Sub\r\n", "    " + line + "\r\n    Exit Sub\r\n"));

    public static ScriptCompletionContext Context(params ScriptCharacterDescription[] characters) => new(characters, []);

    public static ScriptCharacterDescription Character(string id, string[] animations, string[] states) => new(id, animations, states);

    /// <summary>A valid script of about <paramref name="lines"/> lines with records, loops, branches and character calls.</summary>
    public static string Large(int lines = 3000)
    {
        var b = new StringBuilder();
        b.Append("Version 1.0\nType Point\n    X As Double\n    Y As Double\nEnd Type\nDim Owl As Character\nDim Total As Long\n\n");
        b.Append("Public Sub Main()\n    Set Owl = LoadCharacter(\"owl\")\n    Owl.Show\n    Work0 1\nEnd Sub\n\n");
        int k = 0;
        while (Count(b, '\n') < lines)
        {
            b.Append($"Private Sub Work{k}(ByVal n As Long)\n");
            b.Append("    Dim p As Point\n    Dim s As String\n    Dim i As Long\n");
            b.Append("    p.X = n * 2\n    p.Y = p.X + 1\n");
            b.Append("    For i = 1 To 3\n        Total = Total + i\n    Next i\n");
            b.Append("    If p.X > 10 Then\n        s = \"big \" & CStr(p.X)\n    Else\n        s = \"small\"\n    End If\n");
            b.Append("    Owl.Speak s\n    Owl.Play \"Wave\"\nEnd Sub\n\n");
            k++;
        }
        return b.ToString();
    }

    static int Count(StringBuilder b, char c) { int n = 0; for (int i = 0; i < b.Length; i++) if (b[i] == c) n++; return n; }

    public static ScriptAnalysisResult Analyze(string text, ScriptEnvironment? environment = null) =>
        ScriptAnalyzer.Analyze(ScriptDocument.New("test.charscript", text), 0, text, environment);
}
