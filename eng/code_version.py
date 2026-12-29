"""Validate the current checkout and calculate WinUI and Windows Installer versions."""

import argparse
import json
import os
import re
import subprocess


NUMBER = r"(?:0|[1-9][0-9]*)"
CORE = rf"{NUMBER}\.{NUMBER}\.{NUMBER}"
RELEASE_BRANCH = rf"(?:release|hotfix)/({CORE})"


def git(*args):
    return subprocess.check_output(["git", *args], text=True).strip()


def has_gitflow_base():
    refs = git("for-each-ref", "--format=%(refname)", "refs/heads", "refs/remotes/origin").splitlines()
    return any(f"{prefix}/{name}" in refs for prefix in ("refs/heads", "refs/remotes/origin")
               for name in ("main", "master", "develop"))


def expected_version(branch, stable, source, head, revision):
    candidate = re.fullmatch(RELEASE_BRANCH, branch)
    if stable:
        release = re.fullmatch(RELEASE_BRANCH, source or "")
        parents = git("show", "-s", "--format=%P", revision).split()
        if not release or len(parents) != 2 or parents[1] != head:
            raise ValueError("Expected the reviewed release or hotfix head as the second merge parent.")
        expected = re.escape(release[1])
    elif branch == "main":
        expected = CORE
    elif candidate:
        expected = re.escape(candidate[1]) + r"-beta\.[0-9]+"
    elif branch == "develop":
        expected = CORE + r"-alpha\.[0-9]+"
    elif branch.startswith("feature/"):
        expected = CORE + r"-[A-Za-z0-9.-]+\.[0-9]+"
    elif re.fullmatch(r"pull/\d+/merge", branch, flags=re.ASCII):
        expected = CORE + r"-PullRequest[0-9]+\.[0-9]+"
    else:
        raise ValueError("Expected a GitFlow branch or pull request merge.")
    return expected


def gitversion(branch, revision):
    # A detached Actions event or the runner's own ref can otherwise override this checkout.
    env = {key: value for key, value in os.environ.items() if not key.startswith("GITHUB_")}
    executable = os.getenv("GITVERSION_EXE", "dotnet-gitversion")
    info = json.loads(subprocess.check_output(
        [executable, "/config", "GitVersion.yml", "/nonormalize", "/nocache", "/output", "json"],
        env=env, text=True,
    ))
    if info["Sha"] != revision or info["BranchName"] != branch:
        raise ValueError("GitVersion resolved an unexpected checkout.")
    return info


def version_for_checkout(branch, source=None, head=None, *, fork=False):
    revision = git("rev-parse", "HEAD")
    if git("branch", "--show-current") != branch or git("rev-parse", "--is-shallow-repository") != "false":
        raise ValueError("GitVersion requires a named branch and complete history.")

    if fork and (source or head):
        raise ValueError("A fork cannot plan a source release.")

    stable = branch == "main" and bool(source or head)
    expected = expected_version(branch, stable, source, head, revision)

    # Single-branch forks can lack every GitFlow base. Use the checked-out
    # revision for a preview without inventing upstream refs or fetching them.
    if fork and branch.startswith(("feature/", "pull/")) and not has_gitflow_base():
        return {"version": f"0.1.0-fork.g{revision[:12]}", "product_version": "0.1.0", "tag": ""}

    info = gitversion(branch, revision)
    version = info["SemVer"]
    if not re.fullmatch(expected, version):
        raise ValueError(f"Unexpected version {version} on {branch}.")

    numeric = version.split("-", 1)[0]
    major, minor, patch = map(int, numeric.split("."))
    if major > 255 or minor > 255 or patch > 65534:
        raise ValueError("Version exceeds MSI or assembly limits.")

    tag = "v" + version if stable else ""
    if tag and git("tag", "--list", tag) and git("rev-parse", f"refs/tags/{tag}^{{commit}}") != revision:
        raise ValueError(f"{tag} already belongs to a different commit.")
    return {"version": version, "product_version": numeric, "tag": tag}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--branch", required=True)
    parser.add_argument("--source")
    parser.add_argument("--head")
    plan = version_for_checkout(**vars(parser.parse_args()), fork=os.getenv("FORK_BUILD") == "true")
    outputs = "".join(f"{key}={value}\n" for key, value in plan.items())
    print(outputs, end="")
    if path := os.getenv("GITHUB_OUTPUT"):
        with open(path, "a", encoding="utf-8") as output:
            output.write(outputs)
