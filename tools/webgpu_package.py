#!/usr/bin/env python3
# Copyright (c) 2026 Jeremy Ellis and contributors
# SPDX-License-Identifier: Apache-2.0
"""The one CodeBrix.WebGpu.Native version this repository builds and tests with.

The library's project file pins it (src/CodeBrix.Graphics3D.Cycles/CodeBrix.Graphics3D.Cycles.csproj). Every tool takes
the version and the package folder from here, so a package update is one edit there, the package's record in
third_party/dependencies.json, and the few files that cannot run Python (native/manylinux/pins.env, build/nuget/*.nuspec
and the other project files). check() compares all of them and names each one that was left behind.

Nothing is built or tested with another version: package() refuses a package folder of another version, also one named
by CODEBRIX_WEBGPU_PACKAGE, and require_current_build() refuses programs that an earlier build linked to another one.
Records of past runs (evidence folders, dated results in documents, the provenance of a staged payload) keep the version
they were made with.

    python3 tools/webgpu_package.py            print the version
    python3 tools/webgpu_package.py --check    also compare every pin; exit 1 when one differs
"""
import json
import os
import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ID = 'CodeBrix.WebGpu.Native.MitLicenseForever'
PROJECT = ROOT/'src/CodeBrix.Graphics3D.Cycles/CodeBrix.Graphics3D.Cycles.csproj'
REFERENCE = re.compile(r'<PackageReference\s+Include="([^"]+)"\s+Version="\[?([^"\]]+)\]?"')
# Folders whose files record past runs or are unchanged third-party sources, and generated output.
RECORDS = ('native/evidence/', 'parity/evidence/', 'prototype/evidence/', 'research/evidence/', 'native/binaries/', 'third_party/')
# Files that act on the version. Documents are not in the list: they may name an old version as history.
LIVE = {'.py', '.sh', '.env', '.cs', '.csproj', '.props', '.targets', '.nuspec', '.cmake', '.cpp', '.h', '.inc', '.c'}


def references(project):
    """The package references of a project file: {package id: version}."""
    return dict(REFERENCE.findall(project.read_text(encoding='utf-8-sig')))


VERSION = references(PROJECT)[ID]
NAME = ID + ' ' + VERSION


def package():
    """The package folder: CODEBRIX_WEBGPU_PACKAGE, or the pinned version in the NuGet cache. A folder that holds
    another version is refused; a missing default folder is reported by whoever needs a file from it."""
    named = os.environ.get('CODEBRIX_WEBGPU_PACKAGE')
    cache = Path(os.environ.get('NUGET_PACKAGES') or Path.home()/'.nuget/packages')
    folder = Path(named) if named else cache/ID.lower()/VERSION
    manifest = folder/(ID.lower() + '.nuspec')
    if not manifest.is_file():
        if named or folder.exists():
            raise RuntimeError(f'{folder} is not an unpacked {ID} package (no {manifest.name})')
        return folder
    found = re.search(r'<version>([^<]+)</version>', manifest.read_text(encoding='utf-8-sig'))
    if not found or found.group(1) != VERSION:
        raise RuntimeError(f'{folder} holds {ID} {found.group(1) if found else "of an unknown version"}; this repository '
                           f'builds and tests only with {VERSION} ({PROJECT.relative_to(ROOT)})')
    return folder


def require_current_build(build):
    """Refuses a CMake build tree that was configured with another version of the package (its programs load that one)."""
    cache = Path(build)/'CMakeCache.txt'
    if not cache.is_file():
        return
    found = re.search(r'^CODEBRIX_WEBGPU_PACKAGE(?::\w+)?=(.*)$', cache.read_text(), re.M)
    used = re.search(re.escape(ID.lower()) + r'[\\/]([^\\/]+)', found.group(1)) if found else None
    if used and used.group(1) != VERSION:
        raise RuntimeError(f'{build} was built with {ID} {used.group(1)}; this repository builds and tests only with '
                           f'{VERSION}. Build it again first')


def live_files():
    names = subprocess.check_output(['git', 'ls-files', '--cached', '--others', '--exclude-standard', '-z'], cwd=ROOT, text=True)
    for name in sorted(set(names.split('\0'))):
        if name and Path(name).suffix in LIVE and not name.startswith(RECORDS) and (ROOT/name).is_file():
            yield name


def check():
    """Every place that pins a package version and disagrees with the project files, as messages."""
    errors = []
    wanted = {}
    files = list(live_files())
    # One version of a package across all project files; the library's project file decides, where it has the package.
    projects = [name for name in files if name.endswith('.csproj')]
    first = str(PROJECT.relative_to(ROOT))
    for name in sorted(projects, key=lambda n: n != first):
        for package_id, version in references(ROOT/name).items():
            if wanted.setdefault(package_id, (version, name))[0] != version:
                errors.append(f'{name}: {package_id} {version}, but {wanted[package_id][1]} has {wanted[package_id][0]}')
    # The licence records name the versions in use.
    for component in json.loads((ROOT/'third_party/dependencies.json').read_text())['components']:
        name = component.get('name')
        if name in wanted and component['version'] != wanted[name][0]:
            errors.append(f'third_party/dependencies.json: {name} {component["version"]}, in use {wanted[name][0]}')
    runtime = json.loads((ROOT/'compatibility/baseline.json').read_text())['runtime']
    if runtime['version'] != VERSION:
        errors.append(f'compatibility/baseline.json: {ID} {runtime["version"]}, in use {VERSION}')
    pins = re.search(r'^WEBGPU_PACKAGE_VERSION=(\S+)', (ROOT/'native/manylinux/pins.env').read_text(), re.M).group(1)
    if pins != VERSION:
        errors.append(f'native/manylinux/pins.env: {ID} {pins}, in use {VERSION}')
    # Any other file that acts on the runtime package and spells a version out next to its name.
    beside = re.compile(re.escape(ID) + r'''[^0-9\n]{0,40}?(\d+\.\d+\.\d+\.\d+)''', re.I)
    for name in files:
        for found in beside.findall((ROOT/name).read_text(encoding='utf-8-sig', errors='replace')):
            if found != VERSION and not name.endswith('.csproj'):
                errors.append(f'{name}: {ID} {found}, in use {VERSION}')
    return errors


if __name__ == '__main__':
    if '--check' in sys.argv[1:]:
        problems = check()
        if problems:
            sys.exit('Package versions differ from the project files:\n  ' + '\n  '.join(problems))
    print(VERSION)
