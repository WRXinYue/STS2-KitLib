"""Build KitLib mod-bundle projects (core + satellites + thin product loaders)."""

from __future__ import annotations

import os
import subprocess
import sys
from pathlib import Path

_REPO = Path(__file__).resolve().parents[2]
if str(_REPO / "scripts") not in sys.path:
    sys.path.insert(0, str(_REPO / "scripts"))

from lib.mod_products import bundle_projects_for  # noqa: E402
from lib.sts2_profiles import resolve_profile_dir  # noqa: E402


def build_bundle(
    *,
    configuration: str = "Debug",
    sts2_profile: str | None = None,
    sts2_dir: str | None = None,
    kitlib_personal_compat: bool = False,
    product_id: str | None = None,
) -> None:
    resolved_dir = sts2_dir
    if sts2_profile and not resolved_dir:
        resolved_dir = str(resolve_profile_dir(sts2_profile, repo_root=_REPO))

    # Leftover MSBuild/VBCSCompiler nodes hold obj/bin file locks (seen as
    # AbstractionsFacadeGen crashes or MSB3026 copy errors). Same fix as `make build`.
    isolated = os.environ.get("KITLIB_RELEASE_BUILD") == "1"
    if not isolated:
        subprocess.run(["dotnet", "build-server", "shutdown"], check=False)

    for project in bundle_projects_for(product_id):
        cmd = [
            "dotnet",
            "build",
            str(_REPO / project),
            "-c",
            configuration,
            "-v",
            "minimal",
        ]
        if isolated:
            cmd.extend(["--disable-build-servers", "-m:1", "-p:DisableFrameworkModsAfterRestore=true"])
        if sts2_profile:
            cmd.append(f"-p:Sts2Profile={sts2_profile}")
        if resolved_dir:
            cmd.append(f"-p:Sts2Dir={resolved_dir}")
        if kitlib_personal_compat:
            cmd.append("-p:KitLibPersonalCompat=true")
        subprocess.run(cmd, cwd=_REPO, check=True)
