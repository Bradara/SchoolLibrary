using System.Text;
using System.Text.Json;

namespace SchoolLibrary.Services.CodeRunning;

/// <summary>
/// Builds the Python 3 program that Jobe runs. It writes the student's code to a file, compiles it once
/// (mcs for C#, javac for Java, g++ for C++, a syntax check for Python), runs it for every input and prints one JSON line with the results.
/// The code and the inputs travel base64-encoded inside the script, so nothing in them can break out of it.
/// </summary>
public static class CodeRunnerScript
{
    public const string FileName = "runner.py";

    private const string Template = """
        import base64, json, os, re, signal, subprocess, sys

        p = json.loads(base64.b64decode("__PAYLOAD__").decode("utf-8"))
        env = dict(os.environ, LANG="C.UTF-8", LC_ALL="C.UTF-8", HOME=os.getcwd())
        limit = p["maxOutput"]

        def text(value):
            if value is None:
                return ""
            if isinstance(value, bytes):
                value = value.decode("utf-8", errors="replace")
            return value if len(value) <= limit else value[:limit] + "\n..."

        def build(command):
            done = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                  encoding="utf-8", errors="replace", env=env)
            if done.returncode != 0:
                print(json.dumps({"compileError": text(done.stdout)}))
                sys.exit(0)

        # Java wants the file named after the public class and the name of the class with main. Comments, strings
        # and finished blocks are taken out first, so only the top-level declarations are read
        def java_names(source):
            kind = r"(?:class|interface|enum|record)\s+(\w+)"
            bare = re.sub(r'"(?:\\.|[^"\\\n])*"|/\*.*?\*/|//[^\n]*', " ", source, flags=re.S)
            bare = re.sub(r"'(?:\\.|[^'\\\n])'", " ", bare)

            def outer(code):
                while True:
                    shorter = re.sub(r"\{[^{}]*\}", ";", code)
                    if shorter == code:
                        return code
                    code = shorter

            public = re.search(r"\bpublic\s+(?:(?:final|abstract|sealed|strictfp)\s+)*" + kind, outer(bare))
            file_name = public.group(1) if public else "Main"
            entry = re.search(r"\bvoid\s+main\s*\(", bare)
            owner = re.search(r"\b" + kind + r"[^{};]*\{", outer(bare[:entry.start()])) if entry else None
            package = re.search(r"\bpackage\s+([\w.]+)\s*;", bare)
            main_class = owner.group(1) if owner else file_name
            return file_name + ".java", (package.group(1) + "." if package else "") + main_class

        if p["language"] == "csharp":
            with open("Program.cs", "w", encoding="utf-8") as f:
                f.write(p["source"])
            build(["mcs", "-nologo", "-out:Program.exe", "Program.cs"])
            command = ["mono", "Program.exe"]
        elif p["language"] == "java":
            file_name, main_class = java_names(p["source"])
            with open(file_name, "w", encoding="utf-8") as f:
                f.write(p["source"])
            # One light compiler thread and the serial collector: a short program starts faster that way
            light = ["-Xmx256m", "-XX:+UseSerialGC", "-XX:TieredStopAtLevel=1"]
            build(["javac"] + ["-J" + option for option in light] + ["-nowarn", "-encoding", "UTF-8", "-d", ".", file_name])
            command = ["java"] + light + ["-Xss16m", "-Duser.language=en", "-Duser.region=US", "-Dfile.encoding=UTF-8", "-Dstdout.encoding=UTF-8",
                                          "-Dstderr.encoding=UTF-8", "-cp", ".", main_class]
        elif p["language"] == "cpp":
            with open("program.cpp", "w", encoding="utf-8") as f:
                f.write(p["source"])
            build(["g++", "-std=c++17", "-O2", "-o", "program", "program.cpp"])
            command = ["./program"]
        else:
            with open("program.py", "w", encoding="utf-8") as f:
                f.write(p["source"])
            build(["python3", "-m", "py_compile", "program.py"])
            command = ["python3", "program.py"]

        # A crashed C++ program prints nothing by itself: name the signal that ended it
        def crash(code):
            return (signal.strsignal(-code) or "Signal " + str(-code)) if code < 0 else ""

        tests = []
        for stdin in p["stdins"]:
            try:
                r = subprocess.run(command, input=stdin, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                   encoding="utf-8", errors="replace", env=env, timeout=p["timeout"])
                tests.append({"stdout": text(r.stdout), "stderr": text(r.stderr) or crash(r.returncode), "exitCode": r.returncode, "timedOut": False})
            except subprocess.TimeoutExpired as e:
                tests.append({"stdout": text(e.stdout), "stderr": text(e.stderr), "exitCode": -1, "timedOut": True})

        print(json.dumps({"tests": tests}))
        """;

    public static string Build(string language, string sourceCode, IReadOnlyList<string> stdins, int testTimeoutSeconds, int maxOutputChars)
    {
        var payload = JsonSerializer.Serialize(new
        {
            language,
            source = sourceCode,
            stdins,
            timeout = testTimeoutSeconds,
            maxOutput = maxOutputChars,
        });

        return Template.Replace("__PAYLOAD__", Convert.ToBase64String(Encoding.UTF8.GetBytes(payload)));
    }
}
