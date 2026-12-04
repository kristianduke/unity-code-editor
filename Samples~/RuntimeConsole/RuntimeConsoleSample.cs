using UnityEngine;
using UnityEngine.UIElements;

namespace Hitbox.Code.Samples
{
    /// <summary>
    /// A code editor and an interactive console in a game's own UI.
    /// </summary>
    /// <remarks>
    /// The two elements are placed in <c>RuntimeConsole.uxml</c> like any other; this script
    /// only wires the buttons around them. Colouring, line numbers, checking as you type and
    /// completion need nothing else. Running code needs a language that can run: with the
    /// Hitbox Python package installed, the Run button and the console work for Python, and
    /// without it the sample says so and stays an editor.
    /// </remarks>
    [RequireComponent(typeof(UIDocument))]
    public sealed class RuntimeConsoleSample : MonoBehaviour
    {
        #region Fields

        private const string PythonText =
            "# Press Run, or type at the >>> prompt below.\n" +
            "import math\n" +
            "\n" +
            "\n" +
            "def area(radius):\n" +
            "    return math.pi * radius ** 2\n" +
            "\n" +
            "\n" +
            "for radius in range(1, 4):\n" +
            "    print(radius, round(area(radius), 2))\n";

        private const string CSharpText =
            "using UnityEngine;\n" +
            "\n" +
            "public sealed class Spinner : MonoBehaviour\n" +
            "{\n" +
            "    [SerializeField] private float _speed = 90f;\n" +
            "\n" +
            "    private void Update()\n" +
            "    {\n" +
            "        // Degrees a second, about the up axis.\n" +
            "        transform.Rotate(0f, _speed * Time.deltaTime, 0f);\n" +
            "    }\n" +
            "}\n";

        private const string SelectedTabClassName = "sample__tab--selected";
        private const string HiddenConsoleClassName = "sample__console--hidden";
        private const string LightClassName = "sample--light";

        private VisualElement _root;
        private CodeEditorElement _editor;
        private CodeConsoleElement _console;
        private Label _note;
        private Button _pythonTab;
        private Button _csharpTab;
        private Button _runButton;
        private Button _themeButton;

        // What each tab held when it was last left, so that switching loses nothing.
        private string _pythonBuffer = PythonText;
        private string _csharpBuffer = CSharpText;
        private bool _light;

        #endregion

        #region Methods

        private void OnEnable()
        {
            VisualElement document = GetComponent<UIDocument>().rootVisualElement;

            if (document == null) return;

            _root = document.Q<VisualElement>("root");
            _editor = document.Q<CodeEditorElement>("editor");
            _console = document.Q<CodeConsoleElement>("console");
            _note = document.Q<Label>("note");
            _pythonTab = document.Q<Button>("pythonTab");
            _csharpTab = document.Q<Button>("csharpTab");
            _runButton = document.Q<Button>("runButton");
            _themeButton = document.Q<Button>("themeButton");

            if (_editor == null || _console == null) return;

            _pythonTab.clicked += ShowPython;
            _csharpTab.clicked += ShowCSharp;
            _runButton.clicked += Run;
            _themeButton.clicked += ToggleTheme;

            _editor.Text = _pythonBuffer;

            // What a language can do is known once the editor is in a panel, which is where
            // it builds the language's services. One frame later is soon enough.
            _editor.schedule.Execute(Refresh);
        }

        private void OnDisable()
        {
            if (_editor == null || _console == null) return;

            _pythonTab.clicked -= ShowPython;
            _csharpTab.clicked -= ShowCSharp;
            _runButton.clicked -= Run;
            _themeButton.clicked -= ToggleTheme;
        }

        private void ShowPython()
        {
            Show("python");
        }

        private void ShowCSharp()
        {
            Show("csharp");
        }

        private void Show(string languageId)
        {
            if (_editor.LanguageId == languageId) return;

            if (_editor.LanguageId == "python") _pythonBuffer = _editor.Text;
            else _csharpBuffer = _editor.Text;

            _editor.LanguageId = languageId;
            _editor.Text = languageId == "python" ? _pythonBuffer : _csharpBuffer;

            _editor.schedule.Execute(Refresh);
        }

        private void Run()
        {
            // A language that can run scripts offers this service; one that cannot, does not.
            IScriptExecutor executor = _editor.Session?.GetService<IScriptExecutor>();

            if (executor == null) return;

            // The console is somewhere to write to as well as somewhere to type.
            _console.Write(OutputStream.Echo, "# Running the script");

            ExecutionResult result = executor.Execute(_editor.Text, "script.py", _console);

            _console.Report(result);

            // The editor counts lines from nought, as it does everywhere.
            if (!result.Succeeded && result.ErrorLine >= 0 && result.ErrorLine < _editor.Document.LineCount)
            {
                int offset = _editor.Document.GetLineSpan(result.ErrorLine).Start;

                _editor.Select(offset, offset, true);
            }
        }

        private void ToggleTheme()
        {
            _light = !_light;

            _editor.LightTheme = _light;
            _console.LightTheme = _light;
            _themeButton.text = _light ? "Dark" : "Light";

            _root.EnableInClassList(LightClassName, _light);
        }

        private void Refresh()
        {
            bool python = _editor.LanguageId == "python";
            bool canRun = _editor.Session?.GetService<IScriptExecutor>() != null;
            bool canType = python && _console.ActiveSession != null;

            _pythonTab.EnableInClassList(SelectedTabClassName, python);
            _csharpTab.EnableInClassList(SelectedTabClassName, !python);

            _runButton.SetEnabled(canRun);
            _console.EnableInClassList(HiddenConsoleClassName, !canType);

            if (!python) _note.text = "C# is coloured and checked for unbalanced brackets and unfinished strings. It cannot be run here.";
            else if (canRun) _note.text = "Scripts run in an interpreter of their own, with the restricted profile and a time limit.";
            else _note.text = "Running Python needs the Hitbox Python package. Without it this is an editor only: colouring, checks and completion.";
        }

        #endregion
    }
}
