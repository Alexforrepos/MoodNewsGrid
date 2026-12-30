#!/usr/bin/env python3
"""Publish a portable web package and require patched ASP.NET/.NET 10.0.16 or newer 10.0 patch."""
import json
import pathlib
import subprocess
import tempfile
import zipfile

root = pathlib.Path(__file__).resolve().parent.parent
out = root / "artifacts"
out.mkdir(exist_ok=True)
version = "0.2.0"
minimum = "10.0.16"
target = out / f"MoodNewsGrid-{version}-preview-web.zip"
with tempfile.TemporaryDirectory(prefix="moodnews-release-") as directory:
    stage = pathlib.Path(directory)
    subprocess.run(["dotnet", "publish", "MoodNewsGrid.Web/MoodNewsGrid.Web.csproj", "-c", "Release",
                    "--self-contained", "false", "-p:UseAppHost=false", "-p:DebugType=None", "-p:DebugSymbols=false",
                    "-o", str(stage)], cwd=root, check=True)
    # Set both shared-framework minimums in the published runtime configuration.
    # This allows newer 10.0 patches without accepting the vulnerable older runtime.
    cfg_path = stage / "MoodNewsGrid.Web.runtimeconfig.json"
    config = json.loads(cfg_path.read_text())
    runtime = config["runtimeOptions"]
    frameworks = runtime.get("frameworks", [runtime.get("framework", {})])
    assert {f["name"] for f in frameworks} == {"Microsoft.NETCore.App", "Microsoft.AspNetCore.App"}
    for framework in frameworks:
        framework["version"] = minimum
    runtime["rollForward"] = "LatestPatch"
    cfg_path.write_text(json.dumps(config, indent=2) + "\n")
    settings = json.loads((stage / "appsettings.json").read_text())
    assert settings["News"]["Mode"] == "Demo" and settings["Llm"]["Enabled"] is False
    assert settings["Llm"]["ApiKey"] == "" and settings["ConnectionStrings"]["Default"] == ""
    (stage / "START.txt").write_text(
        "MoodNewsGrid 0.2.0 Preview\nRequires ASP.NET Core Runtime 10.0.16+ (10.0.x).\n"
        "Run in this folder: dotnet MoodNewsGrid.Web.dll --urls http://127.0.0.1:8090\n"
        "Open http://127.0.0.1:8090 . Default Demo has no live RSS, database or LLM calls.\n")
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=7) as archive:
        for file in sorted(stage.rglob("*")):
            if file.is_file():
                archive.write(file, f"MoodNewsGrid-{version}-preview/" + file.relative_to(stage).as_posix())
    with zipfile.ZipFile(target) as archive:
        assert archive.testzip() is None
        print(f"{target.name}: {len(archive.namelist())} entries, {target.stat().st_size} bytes")
        print("Runtime minimum:", minimum, "LatestPatch")
