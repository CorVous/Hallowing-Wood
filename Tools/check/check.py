"""Checks a change without opening Unity.

  python Tools/check/check.py                 compile the scripts, then run the guards on every tracked file
  python Tools/check/check.py --staged        guards only, on what is staged (the pre-commit hook runs this)
  python Tools/check/check.py --install-hook  put the pre-commit hook in this clone (once per clone)

The compile uses plain C# against Unity's own assemblies, so it finds C# errors. It does NOT find UdonSharp-only
errors (unsupported APIs, sync limits in the real client) or anything about scenes: those need the open editor.
It needs the .NET SDK and a project that Unity has opened once (Library/ScriptAssemblies).
The repo's own settings are in check.json beside this file. Exit code 1 = something failed.
"""
import fnmatch, glob, json, os, re, shutil, subprocess, sys, tempfile
from xml.sax.saxutils import escape

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
CFG = json.load(open(os.path.join(HERE, "check.json"), encoding="utf-8"))
DEFINES = ["UNITY_5_3_OR_NEWER", "UNITY_2017_1_OR_NEWER", "UNITY_2018_1_OR_NEWER", "UNITY_2019_1_OR_NEWER",
           "UNITY_2020_1_OR_NEWER", "UNITY_2021_1_OR_NEWER", "UNITY_2022_1_OR_NEWER", "UNITY_2022_3_OR_NEWER",
           "UNITY_2022", "UNITY_2022_3", "UNITY_EDITOR", "UNITY_EDITOR_WIN", "UNITY_STANDALONE", "UNITY_STANDALONE_WIN",
           "NET_STANDARD_2_1", "CSHARP_7_3_OR_NEWER", "VRC_SDK_VRCSDK3", "UDON", "UDONSHARP", "UNITY_POST_PROCESSING_STACK_V2"]


def git(*args):
    return subprocess.run(["git", "-C", ROOT, *args], capture_output=True, check=True).stdout.decode("utf-8", "replace")


# ---------- guards ----------

def guards(staged):
    bad = []
    names = git("diff", "--cached", "--name-only", "-z", "--diff-filter=ACMR") if staged else git("ls-files", "-z")
    for path in filter(None, names.split("\0")):
        for pattern, why in CFG.get("never_commit", {}).items():
            if fnmatch.fnmatch(path.lower(), pattern.lower()):
                bad.append(f"{path}: {why}")
    for path, rule in CFG.get("max_synced_fields", {}).items():
        try:
            text = git("show", ":" + path) if staged else open(os.path.join(ROOT, path), encoding="utf-8-sig").read()
        except (subprocess.CalledProcessError, OSError):
            bad.append(f"{path}: not found, so its synced fields were not counted (update Tools/check/check.json)")
            continue
        n = synced_fields(text)
        if n > rule["max"]:
            bad.append(f"{path}: {n} synced fields, the most is {rule['max']}. {rule['why']}")
    return bad


def synced_fields(text):
    text = re.sub(r"/\*.*?\*/", "", text, flags=re.S)
    text = re.sub(r"//[^\n]*", "", text)
    n = 0
    for decl in re.findall(r"\[[^\]]*\bUdonSynced\b[^\]]*\]([^;]*);", text):
        decl = re.sub(r"\([^()]*\)|\{[^{}]*\}|<[^<>]*>|\[[^\]]*\]", "", decl)
        n += decl.count(",") + 1
    return n


# ---------- compile ----------

def sources():
    runtime, editor = [], []
    own = {a.replace("/", os.sep) for a in CFG.get("own_asmdefs", [])}
    for folder, dirs, files in os.walk(os.path.join(ROOT, "Assets")):
        rel = os.path.relpath(folder, ROOT)
        dirs[:] = [d for d in dirs if not d.endswith("~") and not d.startswith(".")]
        if any(f.endswith((".asmdef", ".asmref")) for f in files) and rel not in own:
            dirs[:] = []                       # its own assembly: used as the DLL Unity built
            continue
        is_editor = "Editor" in rel.split(os.sep)
        for f in files:
            if f.endswith(".cs"):
                (editor if is_editor else runtime).append(os.path.join(folder, f))
    return runtime, editor


def references():
    version = re.search(r"m_EditorVersion:\s*(\S+)", open(os.path.join(ROOT, "ProjectSettings", "ProjectVersion.txt")).read()).group(1)
    unity = os.environ.get("UNITY_EDITOR_DIR") or rf"C:\Program Files\Unity\Hub\Editor\{version}\Editor"
    found = glob.glob(os.path.join(unity, "Data", "Managed", "UnityEngine", "*.dll"))
    built = glob.glob(os.path.join(ROOT, "Library", "ScriptAssemblies", "*.dll"))
    if not found or not built:
        sys.exit(f"Can't compile: Unity {version} not found, or this project has never been opened (no Library/ScriptAssemblies).")
    own = {n.lower() + ".dll" for n in CFG.get("own_assemblies", [])}
    skip = lambda p: os.path.basename(p).lower().startswith("assembly-csharp") or os.path.basename(p).lower() in own
    found += [p for p in built if not skip(p)]
    for base in ("Packages", os.path.join("Library", "PackageCache"), "Assets"):
        for folder, dirs, files in os.walk(os.path.join(ROOT, base)):
            dirs[:] = [d for d in dirs if not d.endswith("~") and d.lower() not in ("android", "ios", "x86", "x64", "x86_64", "arm64")]
            found += [os.path.join(folder, f) for f in files if f.lower().endswith(".dll") and managed(os.path.join(folder, f))]
    seen, out = {"vrccore-standalone.dll"}, []    # the editor compiles against VRCCore-Editor, which has the same types
    for p in found:
        key = os.path.basename(p).lower()
        if key not in seen:
            seen.add(key)
            out.append(p)
    return out


def managed(path):
    """True for a .NET DLL: its PE header has a CLR directory. Native DLLs can't be referenced."""
    try:
        with open(path, "rb") as f:
            b = f.read(1024)
        pe = int.from_bytes(b[60:64], "little")
        opt = pe + 24
        clr = opt + (208 if int.from_bytes(b[opt:opt + 2], "little") == 0x10B else 224)
        return b[pe:pe + 2] == b"PE" and int.from_bytes(b[clr:clr + 4], "little") != 0
    except (OSError, IndexError):
        return False


def build(name, files, refs, work):
    folder = os.path.join(work, name)
    os.makedirs(folder)
    items = "".join(f'<Compile Include="{escape(f)}" />' for f in files)
    items += "".join(f'<Reference Include="{escape(r)}" Private="false" />' for r in refs)
    defines = ";".join(DEFINES + CFG.get("defines", []))
    proj = os.path.join(folder, name + ".csproj")
    with open(proj, "w", encoding="utf-8") as f:
        f.write(f"""<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>netstandard2.1</TargetFramework>
<EnableDefaultCompileItems>false</EnableDefaultCompileItems><LangVersion>9.0</LangVersion><Nullable>disable</Nullable>
<AllowUnsafeBlocks>true</AllowUnsafeBlocks><GenerateAssemblyInfo>false</GenerateAssemblyInfo><WarningLevel>0</WarningLevel>
<TreatWarningsAsErrors>false</TreatWarningsAsErrors><DefineConstants>{defines}</DefineConstants></PropertyGroup>
<ItemGroup>{items}</ItemGroup></Project>""")
    r = subprocess.run(["dotnet", "build", proj, "-nologo", "-v:q", "-clp:NoSummary;ErrorsOnly"],
                       cwd=folder, capture_output=True, text=True, encoding="utf-8", errors="replace")
    errors = sorted({re.sub(r"\s*\[[^\]]*\.csproj\]$", "", ln).replace(ROOT + os.sep, "").strip()
                     for ln in (r.stdout + r.stderr).splitlines() if re.search(r"\berror\b", ln)})
    if r.returncode and not errors:
        errors = [(r.stdout + r.stderr).strip()[-800:] or "dotnet build failed without a message"]
    dll = os.path.join(folder, "bin", "Debug", "netstandard2.1", name + ".dll")
    return errors, dll


def compile_all():
    if not shutil.which("dotnet"):
        sys.exit("Can't compile: the .NET SDK (dotnet) is not installed.")
    runtime, editor = sources()
    refs = references()
    work = tempfile.mkdtemp(prefix="vrc_check_")
    try:
        errors, dll = build("Runtime", runtime, refs, work)
        if errors:
            return [f"Compile: {len(errors)} error(s) in the world scripts (editor scripts not tried)"] + errors[:40]
        print(f"World scripts compile ({len(runtime)} files).")
        if editor:
            errors, _ = build("EditorScripts", editor, refs + [dll], work)
            if errors:
                return [f"Compile: {len(errors)} error(s) in the editor scripts"] + errors[:40]
            print(f"Editor scripts compile ({len(editor)} files).")
        return []
    finally:
        shutil.rmtree(work, ignore_errors=True)


def install_hook():
    hooks = git("rev-parse", "--git-path", "hooks").strip()
    target = os.path.join(hooks if os.path.isabs(hooks) else os.path.join(ROOT, hooks), "pre-commit")
    body = open(os.path.join(HERE, "pre-commit"), encoding="utf-8").read().replace("\r\n", "\n")
    if os.path.exists(target) and open(target, encoding="utf-8").read() != body:
        sys.exit(f"{target} already exists and is different. Merge the two by hand.")
    os.makedirs(os.path.dirname(target), exist_ok=True)
    with open(target, "w", encoding="utf-8", newline="\n") as f:
        f.write(body)
    os.chmod(target, 0o755)
    print("Installed", target)


if __name__ == "__main__":
    if "--install-hook" in sys.argv:
        install_hook()
        sys.exit(0)
    staged = "--staged" in sys.argv
    problems = guards(staged)
    if not staged:
        problems += compile_all()
    for p in problems:
        print(p, file=sys.stderr)
    if problems:
        sys.exit(1)
    if not staged:
        print("All checks passed.")
