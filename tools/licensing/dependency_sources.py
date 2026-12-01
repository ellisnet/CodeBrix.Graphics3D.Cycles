#!/usr/bin/env python3
# Copyright (c) 2026 Jeremy Ellis and contributors
# SPDX-License-Identifier: Apache-2.0
"""Stage and verify filtered dependency snapshots; never fetch during a build.

Initial staging is outside the repository. Review the scan before importing.
The committed manifest records every original and modified file hash.
"""
import argparse
import hashlib
import json
import shutil
import subprocess
import tarfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MIGRATION = Path.home()/'ClaudeHome/cycles-license-migration-20261018'
FETCHED = MIGRATION/'dependency-source'
STAGE = MIGRATION/'dependency-stage'
DEST = ROOT/'third_party/deps'
MANIFEST = ROOT/'third_party/dependency-imports.json'
EXCLUDED = {
    'boost/boost/process/v2/ext/detail/proc_info.hpp': 'CC-BY-4.0 code; policy permits this license only for non-code.',
    'boost/boost/python/detail/python22_fixed.h': 'Unused legacy Python 2 implementation; not included in the reviewed Boost profile.',
    'boost/boost/outcome/outcome.gdb.py': 'Unlicensed optional debugger helper.',
    'tiff/libtiff/tif_lzw.c': 'Legacy Berkeley advertising condition; unused TIFF decoder omitted from this metadata-header dependency profile.',
    'zstd/COPYING': 'Unselected GPL alternative text; BSD alternative retained in LICENSE and original dual-license headers.',
}


# Components added after the initial import come from one reviewed release
# archive each (pinned by SHA-256). The archive is an explicit input of the
# 'add' action and is never fetched; the per-file licence review is a separate
# committed input whose own SHA-256 is recorded in the component entry.
ARCHIVES = {
    'oidn': dict(source='https://github.com/RenderKit/oidn/releases/download/v2.5.1/oidn-2.5.1.src.tar.gz',
                 archiveSha256='e71fd043a70f1cc80e301d1b90df6c1f536098c4dd94baa612742f6db3369c36',
                 version='v2.5.1', root='oidn-2.5.1/', license='Apache-2.0',
                 review=ROOT/'third_party/oidn-license-review.json',
                 # CPU (and, for osx-arm64, Metal) device profile: the GPU device
                 # sources, their vendored external libraries, test/example apps,
                 # training scripts and documentation are not imported.
                 excludedDirectories={
                     'external/': 'CUTLASS, Composable Kernel, Level Zero and Catch2: used only by the CUDA, HIP and SYCL devices and the test app, all disabled.',
                     'devices/cuda/': 'CUDA device: disabled on every RID (a CUDA Runtime build installs a proprietary licence).',
                     'devices/hip/': 'HIP device: disabled on every RID.',
                     'devices/sycl/': 'SYCL device: disabled on every RID.',
                     'apps/': 'Example and test applications: OIDN_APPS is OFF.',
                     'training/': 'Python training scripts: not built and not shipped.',
                     'doc/': 'Documentation sources, including doc/BINARY-LICENSE.txt (installed only by a CUDA Runtime build, never made).',
                 },
                 excludedFiles={
                     'readme.pdf': 'Generated documentation.',
                     'third-party-programs.txt': 'Notice inventory of the binary release (oneTBB, PyTorch, pytorch-msssim, Catch2, CUTLASS, DPC++); none of those is imported or built here except oneTBB, which ships from its own reviewed snapshot with its own notices.',
                     'third-party-programs-DPCPP.txt': 'DPC++ notices: SYCL device only, disabled.',
                     'third-party-programs-oneTBB.txt': 'oneTBB notices: oneTBB ships from its own reviewed snapshot with its own notices.',
                 },
                 scripts={'scripts/blob_to_cpp.py'}),
    'embree': dict(source='https://github.com/RenderKit/embree/archive/refs/tags/v4.4.1.tar.gz',
                   archiveSha256='dcf338cc61b636c871ccf370e673bfd380c5ecb71ce49ad50f28e1d4ec9995dc',
                   version='v4.4.1', root='embree-4.4.1/', license='Apache-2.0 AND MIT',
                   review=ROOT/'third_party/embree-license-review.json',
                   # CPU library profile (the product CPU device's BVH): the SYCL GPU kernels and their Level Zero
                   # headers, tutorials, tests, the superbuild, documentation and packaging scripts are not imported.
                   excludedDirectories={
                       'kernels/sycl/': 'SYCL GPU kernels: EMBREE_SYCL_SUPPORT is OFF on every RID.',
                       'kernels/level_zero/': 'Level Zero headers (MIT): used only by the SYCL GPU build, disabled.',
                       'tutorials/': 'Example applications and their third-party libraries (ImGui, GLFW, stb, TinyEXR, OpenEXR, USD and others): EMBREE_TUTORIALS is OFF.',
                       'tests/': 'Test scripts, models and Catch2: not built (the top-level CMakeLists.txt is adapted).',
                       'superbuild/': 'Dependency superbuild of the binary releases: not used (oneTBB ships from its own reviewed snapshot).',
                       'doc/': 'Documentation sources.',
                       'man/': 'Generated man pages (package.cmake is adapted not to install them).',
                   },
                   excludedFiles={
                       'readme.pdf': 'Generated documentation.',
                       'third-party-programs.txt': 'Notice inventory of the binary releases (tutorial and SYCL components, oneTBB, OIDN); only the library sources are imported, and sse2neon (MIT) is recorded per file.',
                       'third-party-programs-DPCPP.txt': 'DPC++ notices: SYCL only, disabled.',
                       'third-party-programs-oneAPI-DPCPP.txt': 'oneAPI DPC++ compiler EULA notices: SYCL only, disabled.',
                       'third-party-programs-TBB.txt': 'oneTBB notices: oneTBB ships from its own reviewed snapshot with its own notices.',
                       'third-party-programs-OIDN.txt': 'Open Image Denoise notices: OIDN ships from its own reviewed snapshot.',
                       'common/cmake/dep_level_zero.cmake': 'Level Zero dependency for the SYCL build, disabled.',
                       'requirements.txt': 'Python requirements of the test and benchmark scripts.',
                       'CTestConfig.cmake': 'CDash test configuration (tests are not built).',
                   },
                   scripts=set()),
}


# Components replaced after the initial import (a version bump) come from one reviewed upstream
# revision each, read from a clean checkout of that revision. The checkout is an explicit input of the
# 'candidate' and 'replace' actions and is never fetched; selected() is the import filter, as for the
# initial import; the per-file licence review is a separate committed input whose own SHA-256 is
# recorded in the component entry (MAINTAINER-README.txt, "Updating a dependency snapshot").
REPLACEMENTS = {
    'yaml-cpp': dict(source='https://github.com/jbeder/yaml-cpp.git',
                     revision='f7320141120f720aecc4c32be25586e7da9eb978', version='0.8.0',
                     includes=['include/','src/','cmake/'], license='MIT',
                     review=ROOT/'third_party/yaml-cpp-license-review.json'),
    'minizip': dict(source='https://github.com/zlib-ng/minizip-ng.git',
                    revision='f3ed731e27a97e30dffe076ed5e0537daae5c1bd', version='4.0.10',
                    includes=['cmake/'], license='Zlib',
                    review=ROOT/'third_party/minizip-license-review.json'),
    'ocio': dict(source='https://github.com/AcademySoftwareFoundation/OpenColorIO.git',
                 revision='c52966a6677723d5bd2dbef0ccec3fed9cbc3790', version='2.5.2',
                 includes=['include/','src/','share/cmake/','share/ocio/','ext/','vendor/CMakeLists.txt','tests/CMakeLists.txt'],
                 license='BSD-3-Clause', review=ROOT/'third_party/ocio-license-review.json'),
}
SUMMARY = ROOT/'third_party/dependency-license-review.json'


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def policy():
    old = json.loads((ROOT/'third_party/provenance.json').read_text())
    sources = {s['name']:s for s in old['sources']}
    roots = {
        'oiio': (Path.home()/'ClaudeHome/oiio-cycles-webgpu', 'OpenImageIO',
                 ['src/include/','src/cmake/','src/libOpenImageIO/','src/libutil/',
                  'src/libtexture/','src/build-scripts/hidesymbols.map','src/build-scripts/hidesymbols_osx.map','src/fonts/CMakeLists.txt','src/build-scripts/OpenImageIO.pc.in'],
                 'Apache-2.0 AND BSD-3-Clause AND MIT'),
        'ocio': (Path.home()/'ClaudeHome/ocio-cycles-webgpu', 'OpenColorIO',
                 ['include/','src/','share/cmake/','share/ocio/','ext/',
                  'vendor/CMakeLists.txt','tests/CMakeLists.txt'], 'BSD-3-Clause'),
        'fmt': (Path.home()/'ClaudeHome/oiio-cycles-webgpu/ext/fmt','fmt',
                ['include/','src/','support/cmake/'], 'MIT'),
        'robin-map': (Path.home()/'ClaudeHome/oiio-cycles-webgpu/ext/robin-map','robin-map',
                      ['include/','cmake/'], 'MIT'),
        'pystring': (ROOT/'prototype/work/ocio-build/ext/build/pystring/src/pystring_install','pystring',[], 'BSD-3-Clause'),
        'yaml-cpp': (ROOT/'prototype/work/ocio-build/ext/build/yaml-cpp/src/yaml-cpp_install','yaml-cpp',
                     ['include/','src/','cmake/'], 'MIT'),
        'minizip': (ROOT/'prototype/work/ocio-build/ext/build/libminizip-ng/src/minizip-ng_install','minizip-ng',
                    ['cmake/'], 'Zlib'),
    }
    for id,(path,key,includes,license) in roots.items():
        s=sources[key]
        yield id,dict(path=path,source=s['url'],revision=s['revision'],version=s['version'],
                      includes=includes,license=license)
    selected = {
        'openexr':(['src/bin/CMakeLists.txt','src/lib/','src/bindings/','cmake/','share/'], 'BSD-3-Clause'),
        'imath':(['src/Imath/','src/python/','src/CMakeLists.txt','cmake/','config/','share/'], 'BSD-3-Clause'),
        'tbb':(['integration/cmake/','integration/linux/env/','integration/windows/env/','integration/mac/env/','integration/pkg-config/tbb.pc.in','include/','src/','cmake/'], 'Apache-2.0'),
        'zlib':(['win32/zlib1.rc'], 'Zlib'),
        'zstd':(['lib/','build/cmake/'], 'BSD-3-Clause'),
        'png':(['scripts/','arm/','intel/','powerpc/','mips/','loongarch/'], 'libpng-2.0'),
        'jpeg':(['release/','md5/','cmakescripts/','simd/','win/','sharedlib/','doc/'], 'IJG AND BSD-3-Clause AND Zlib'),
        'expat':(['expat/lib/','expat/cmake/'], 'MIT'),
        'tiff':(['libtiff/','port/','cmake/','build/CMakeLists.txt'], 'libtiff'),
        'pugixml':(['src/','scripts/pugixml-config.cmake.in','scripts/pugixml.pc.in','scripts/pugixml_dll.rc'], 'MIT'),
    }
    for s in json.loads((FETCHED/'fetch.json').read_text()):
        includes,license=selected[s['name']]
        yield s['name'],dict(path=FETCHED/s['name'],source=s['url'],revision=s['revision'],
                             version=s['tag'],includes=includes,license=license)
    yield 'boost',dict(path=FETCHED/'boost_1_83_0',source='https://archives.boost.io/release/1.83.0/source/boost_1_83_0.tar.bz2',
                       archiveSha256=digest(FETCHED/'boost_1_83_0.tar.bz2'),version='1.83.0',
                       includes=['boost/']+['libs/'+n+'/src/' for n in
                           ['atomic','chrono','date_time','filesystem','iostreams','regex','system','thread']],license='BSL-1.0')


def selected_archive(id,name):
    spec=ARCHIVES[id];path=Path(name)
    if any(p.startswith('.') for p in path.parts): return False
    if name in spec['excludedFiles'] or any(name.startswith(d) for d in spec['excludedDirectories']): return False
    if name.startswith('scripts/'): return name in spec['scripts']
    return True


def selected(id,name,includes):
    path=Path(name)
    # No repository metadata, tests, docs with separate asset licenses, binaries,
    # maintenance scripts, bootstrap/autotools, or unrelated plugins are imported.
    if any(p.startswith('.') for p in path.parts): return False
    if id+'/'+name in EXCLUDED: return False
    if id=='jpeg' and name.startswith(('md5/','doc/html/')): return False
    if path.suffix.lower() in {'.png','.jpg','.jpeg','.gif','.svg','.pdf','.ttf','.exr','.dpx','.html'}: return False
    if id=='png' and (name=='pngusr.dfa' or path.suffix in {'.3','.5'}): return True
    if id=='png' and name.startswith('scripts/autoconf/'): return False
    if id=='zlib' and name=='zconf.h': return False  # CMake generates this; never mutate vendored input.
    if id=='zlib' and name in {'zconf.h.cmakein','zlib.pc.cmakein','zlib.3'}: return True
    if id=='jpeg' and path.suffix=='.1': return True
    if id=='jpeg' and name=='README.ijg': return True
    if id=='expat' and name=='README.md': return False  # Root alias; actual expat/README.md is retained.
    if id=='tiff' and name in {'VERSION','RELEASE-DATE','configure.ac'}: return True
    if id=='boost': return name=='LICENSE_1_0.txt' or any(name.startswith(n) for n in includes)
    if id=='oiio' and len(path.parts)>1 and path.parts[0]=='src' and path.parts[1].endswith('.imageio'):
        return path.parts[1] not in {'ffmpeg.imageio','raw.imageio','heif.imageio','dicom.imageio','openvdb.imageio','tiff.imageio','webp.imageio','jpeg2000.imageio','gif.imageio','ptex.imageio','r3d.imageio'}
    if id=='ocio' and name.startswith(('src/apps/','src/bindings/','src/libutils/')):
        return name.count('/')==2 and name.endswith('/CMakeLists.txt')
    if id=='ocio' and name.startswith('ext/'):
        return not any(p in ['patches','tests'] for p in path.parts)
    if id=='expat' and path.parts[0]=='expat' and len(path.parts)==2:
        return path.suffix in {'.txt','.cmake','.in'} or path.name in {'COPYING','Changes','README.md','AUTHORS'}
    if len(path.parts)==1:
        return path.suffix in {'.c','.h','.cpp','.in','.txt','.cmake','.md','.rst','.def','.map','.cmakein'} or path.name in {'LICENSE','COPYING','README','AUTHORS','NEWS'}
    return any(name==p or (p.endswith('/') and name.startswith(p)) for p in includes)


def transform(id,name,data):
    """Small reviewed adaptations to permissively licensed build files only."""
    changes = {
        ('oiio','CMakeLists.txt'): [
            ('if (PROJECT_IS_TOP_LEVEL)\n    include (testing)',
             'if (PROJECT_IS_TOP_LEVEL AND OIIO_BUILD_TESTS)\n    include (testing)'),
            ('include (packaging)', '# CodeBrix builds the dependency library; standalone CPack installers are excluded.')],
        ('tiff','libtiff/CMakeLists.txt'): [('        tif_lzw.c\n','')],
        ('jpeg','CMakeLists.txt'): [('add_subdirectory(md5)',
            '# CodeBrix: omit the unused standalone checksum test utility.')],
        ('oidn','CMakeLists.txt'): [(
            '    ${PROJECT_SOURCE_DIR}/README.md\n'
            '    ${PROJECT_SOURCE_DIR}/readme.pdf\n'
            '    ${PROJECT_SOURCE_DIR}/CHANGELOG.md\n'
            '    ${PROJECT_SOURCE_DIR}/third-party-programs.txt\n'
            '    ${PROJECT_SOURCE_DIR}/third-party-programs-DPCPP.txt\n'
            '    ${PROJECT_SOURCE_DIR}/third-party-programs-oneTBB.txt\n',
            '    ${PROJECT_SOURCE_DIR}/README.md\n'
            '    ${PROJECT_SOURCE_DIR}/CHANGELOG.md\n')],
        ('oidn','cmake/oidn_package.cmake'): [(
            '  # Normally we would use ${CMAKE_INSTALL_FULL_LIBDIR} but since the final install prefix is in\n'
            '  # OIDN_INSTALL_RPATH_PREFIX for external projects, we need to determine the full path manually.\n'
            '  if(CMAKE_INSTALL_LIBDIR)\n'
            '    if(IS_ABSOLUTE ${CMAKE_INSTALL_LIBDIR})\n'
            '      set(CMAKE_INSTALL_RPATH "${CMAKE_INSTALL_LIBDIR}")\n'
            '    else()\n'
            '      set(CMAKE_INSTALL_RPATH "${OIDN_INSTALL_RPATH_PREFIX}/${CMAKE_INSTALL_LIBDIR}")\n'
            '    endif()\n'
            '  else()\n'
            '    set(CMAKE_INSTALL_RPATH "${OIDN_INSTALL_RPATH_PREFIX}/lib")\n'
            '  endif()\n',
            '  # CodeBrix: the libraries are packaged side by side; each finds the others in its own\n'
            '  # directory, never in the build prefix.\n'
            '  if(APPLE)\n'
            '    set(CMAKE_INSTALL_RPATH "@loader_path")\n'
            '  else()\n'
            '    set(CMAKE_INSTALL_RPATH "$ORIGIN")\n'
            '  endif()\n')],
        ('embree','CMakeLists.txt'): [('ADD_SUBDIRECTORY(tests)\n','# CodeBrix: the test tree is not imported.\n'),(
            'CONFIGURE_FILE(\n  "${PROJECT_SOURCE_DIR}/kernels/config.h.in"\n  "${PROJECT_SOURCE_DIR}/kernels/config.h"\n  )\n\n'
            'INCLUDE_DIRECTORIES(${PROJECT_BINARY_DIR})\n\n'
            'CONFIGURE_FILE(\n  "${PROJECT_SOURCE_DIR}/kernels/rtcore_config.h.in"\n  "${PROJECT_SOURCE_DIR}/include/embree4/rtcore_config.h"\n)\n\n'
            'CONFIGURE_FILE(\n  "${PROJECT_SOURCE_DIR}/kernels/hash.h.in"\n  "${PROJECT_SOURCE_DIR}/kernels/hash.h"\n)\n'
            'CONFIGURE_FILE(\n  "${PROJECT_SOURCE_DIR}/kernels/export.linux.map.in"\n  "${PROJECT_SOURCE_DIR}/kernels/export.linux.map"\n)\n'
            'CONFIGURE_FILE(\n  "${PROJECT_SOURCE_DIR}/kernels/export.macosx.map.in"\n  "${PROJECT_SOURCE_DIR}/kernels/export.macosx.map"\n)\n',
            '# CodeBrix: the generated headers go to the build tree, never into the reviewed source snapshot. They keep\n'
            '# their relative layout, so the sources\' "../config.h", "../hash.h" and "../include/embree4/rtcore_config.h"\n'
            '# resolve through the include directories below; the export maps are the shipped ones (no API namespace).\n'
            'CONFIGURE_FILE(\n  "${PROJECT_SOURCE_DIR}/kernels/config.h.in"\n  "${PROJECT_BINARY_DIR}/kernels/config.h"\n  )\n\n'
            'INCLUDE_DIRECTORIES(${PROJECT_BINARY_DIR})\n\n'
            'CONFIGURE_FILE(\n  "${PROJECT_SOURCE_DIR}/kernels/rtcore_config.h.in"\n  "${PROJECT_BINARY_DIR}/include/embree4/rtcore_config.h"\n)\n\n'
            'CONFIGURE_FILE(\n  "${PROJECT_SOURCE_DIR}/kernels/hash.h.in"\n  "${PROJECT_BINARY_DIR}/kernels/hash.h"\n)\n'
            'FILE(MAKE_DIRECTORY "${PROJECT_BINARY_DIR}/kernels/common")\n'
            'INCLUDE_DIRECTORIES("${PROJECT_BINARY_DIR}/kernels/common" "${PROJECT_BINARY_DIR}/kernels" "${PROJECT_BINARY_DIR}/include/embree4")\n')],
        ('embree','common/cmake/package.cmake'): [(
            'IF (NOT WIN32)\n  INSTALL(DIRECTORY man/man3 DESTINATION "${CMAKE_INSTALL_MANDIR}" COMPONENT devel)\nENDIF()\n',
            '# CodeBrix: the generated man pages are not imported.\n'),(
            'INSTALL(DIRECTORY include/embree4 DESTINATION "${CMAKE_INSTALL_INCLUDEDIR}" COMPONENT devel)\n',
            'INSTALL(DIRECTORY include/embree4 DESTINATION "${CMAKE_INSTALL_INCLUDEDIR}" COMPONENT devel)\n'
            '# CodeBrix: the configured header is generated in the build tree (CMakeLists.txt).\n'
            'INSTALL(FILES "${PROJECT_BINARY_DIR}/include/embree4/rtcore_config.h" DESTINATION "${CMAKE_INSTALL_INCLUDEDIR}/embree4" COMPONENT devel)\n'),(
            'INSTALL(FILES "${PROJECT_SOURCE_DIR}/readme.pdf" DESTINATION "${CMAKE_INSTALL_DOCDIR}" COMPONENT lib)\n'
            'INSTALL(FILES "${PROJECT_SOURCE_DIR}/third-party-programs.txt" DESTINATION "${CMAKE_INSTALL_DOCDIR}" COMPONENT lib)\n'
            'INSTALL(FILES "${PROJECT_SOURCE_DIR}/third-party-programs-TBB.txt" DESTINATION "${CMAKE_INSTALL_DOCDIR}" COMPONENT lib)\n'
            'INSTALL(FILES "${PROJECT_SOURCE_DIR}/third-party-programs-OIDN.txt" DESTINATION "${CMAKE_INSTALL_DOCDIR}" COMPONENT lib)\n'
            'INSTALL(FILES "${PROJECT_SOURCE_DIR}/third-party-programs-DPCPP.txt" DESTINATION "${CMAKE_INSTALL_DOCDIR}" COMPONENT lib)\n'
            'INSTALL(FILES "${PROJECT_SOURCE_DIR}/third-party-programs-oneAPI-DPCPP.txt" DESTINATION "${CMAKE_INSTALL_DOCDIR}" COMPONENT lib)\n',
            '# CodeBrix: the PDF and the notice inventories of the binary releases are not imported.\n')],
        ('oidn','core/thread.cpp'): [(
            '#if defined(__linux__)\n'
            '  #include <sched.h>\n'
            '  #include <unordered_set>\n'
            '#elif defined(__APPLE__)\n',
            '#if defined(__linux__)\n'
            '  #include <sched.h>\n'
            '  #include <unordered_set>\n'
            '  #if defined(__ANDROID__)\n'
            '    // CodeBrix: bionic has no pthread_{get,set}affinity_np. Every call below acts on the\n'
            '    // calling thread (pthread_self()), which sched_{get,set}affinity address as pid 0.\n'
            '    #define pthread_getaffinity_np(thread, size, set) sched_getaffinity(0, size, set)\n'
            '    #define pthread_setaffinity_np(thread, size, set) sched_setaffinity(0, size, set)\n'
            '  #endif\n'
            '#elif defined(__APPLE__)\n')],
    }
    if (id,name) not in changes: return data
    content=data.decode()
    for before,after in changes[id,name]:
        if content.count(before)!=1:raise RuntimeError('Upstream build adaptation changed: '+id+'/'+name)
        content=content.replace(before,after)
    description={'oiio':'omit disabled test scaffolding and standalone CPack installers.',
                 'embree':{'CMakeLists.txt':'omit the test tree, which is not imported; generate the configured headers in the build tree, never in the source snapshot.',
                           'common/cmake/package.cmake':'install only the imported documentation files (the man pages, the PDF and the notice inventories of the binary releases are not in the snapshot) and the configured header from the build tree.'}.get(name),
                 'tiff':'omit the disabled legacy LZW decoder from the source list.',
                 'jpeg':'omit the unused checksum test program; image codecs are unchanged.',
                 'oidn':{'CMakeLists.txt':'install only the imported documentation files (the PDF and the notice inventories of unimported components are not in the snapshot).',
                         'cmake/oidn_package.cmake':'relocatable install run path (the libraries find each other in their own directory, never the build prefix).',
                         'core/thread.cpp':'Android (bionic) thread affinity through sched_getaffinity/sched_setaffinity; other platforms unchanged.'}.get(name)}[id]
    comment='// ' if Path(name).suffix in {'.c','.cpp','.h','.hpp'} else '# '
    return (comment+'Modified by CodeBrix: '+description+'\n'+comment+'Copyright (c) 2026 Jeremy Ellis and contributors\n'+content).encode()


def prepare(destination):
    """Prepare a deterministic candidate outside Git for review and scanning."""
    if destination.exists():raise RuntimeError('Refusing to replace an existing candidate')
    if destination.is_relative_to(ROOT):raise RuntimeError('Review candidates must be outside the repository')
    components=[]
    for id,p in policy():
        source=p['path']
        if (source/'.git').exists():
            if subprocess.check_output(['git','-C',str(source),'rev-parse','HEAD'],text=True).strip()!=p['revision']:
                raise RuntimeError('Changed upstream revision: '+id)
            names=subprocess.check_output(['git','-C',str(source),'ls-files','-z'],text=True).rstrip('\0').split('\0')
        else:names=[str(q.relative_to(source)) for q in source.rglob('*') if q.is_file()]
        rows=[];excluded=[]
        for name in sorted(names):
            if not selected(id,name,p['includes']):
                excluded.append(dict(path=name,reason=EXCLUDED.get(id+'/'+name,'Outside the reviewed source/build profile.')));continue
            src=source/name
            if src.is_symlink():raise RuntimeError('Unreviewed source symlink: '+str(src))
            original=src.read_bytes();data=transform(id,name,original)
            dest=destination/id/name;dest.parent.mkdir(parents=True,exist_ok=True);dest.write_bytes(data)
            rows.append(dict(path=name,sourceSha256=hashlib.sha256(original).hexdigest(),sha256=digest(dest),modified=data!=original))
        entry={k:v for k,v in p.items() if k not in ['path','includes']}
        entry.update(id=id,files=rows,excluded=excluded);components.append(entry)
        print(id,len(rows),'candidate files',flush=True)
    manifest=dict(schemaVersion=2,importerSha256=digest(Path(__file__)),components=components)
    destination.with_suffix('.json').write_text(json.dumps(manifest,indent=2)+'\n')


def import_reviewed(candidate,review):
    """Copy only an exactly reviewed candidate. The review is a separate input."""
    if DEST.exists() or MANIFEST.exists():raise RuntimeError('Existing dependency import requires a deliberate update')
    manifest=json.loads(candidate.with_suffix('.json').read_text())
    approval=json.loads(review.read_text())
    if approval.get('approved') is not True or approval['manifestSha256']!=digest(candidate.with_suffix('.json')):
        raise RuntimeError('Candidate has no matching completed license review')
    expected={c['id']+'/'+f['path']:f['sha256'] for c in manifest['components'] for f in c['files']}
    actual={str(p.relative_to(candidate)):digest(p) for p in candidate.rglob('*') if p.is_file()}
    if actual!=expected:raise RuntimeError('Candidate changed after review')
    for c in manifest['components']:
        for f in c['files']:
            row=approval['files'][c['id']+'/'+f['path']]
            if not row.get('license') or not row.get('basis'):raise RuntimeError('Incomplete per-file license review')
            f.update(license=row['license'],licenseBasis=row['basis'])
    manifest['reviewSha256']=digest(review)
    shutil.copytree(candidate,DEST)
    MANIFEST.write_text(json.dumps(manifest,indent=2)+'\n')
    verify()


def archive_rows(id,archive):
    """Selected (name, original bytes, imported bytes) of a reviewed archive."""
    spec=ARCHIVES[id]
    if digest(archive)!=spec['archiveSha256']:raise RuntimeError('Archive is not the reviewed release: '+str(archive))
    rows=[];excluded=[]
    with tarfile.open(archive,'r:gz') as tar:
        for member in sorted(tar.getmembers(),key=lambda m:m.name):
            if member.isdir():continue
            if not member.name.startswith(spec['root']):raise RuntimeError('Unexpected archive path: '+member.name)
            name=member.name[len(spec['root']):]
            if not member.isfile():raise RuntimeError('Unreviewed archive link or special file: '+member.name)
            if not selected_archive(id,name):
                reason=spec['excludedFiles'].get(name) or next((r for d,r in spec['excludedDirectories'].items() if name.startswith(d)),
                    'Repository metadata or unused maintenance script.')
                excluded.append(dict(path=name,reason=reason));continue
            original=tar.extractfile(member).read()
            rows.append((name,original,transform(id,name,original)))
    return rows,excluded


def add_archive_component(id,archive):
    """Import one reviewed archive component into an existing verified import."""
    # The importer itself changes when a component is added; the snapshot
    # contents are verified first and the new importer hash is recorded below.
    verify(importer=False);spec=ARCHIVES[id]
    manifest=json.loads(MANIFEST.read_text())
    if any(c['id']==id for c in manifest['components']) or (DEST/id).exists():
        raise RuntimeError('Component already imported: '+id)
    review=json.loads(spec['review'].read_text())
    if review.get('approved') is not True or review.get('archiveSha256')!=spec['archiveSha256']:
        raise RuntimeError('Archive has no matching completed license review')
    rows,excluded=archive_rows(id,archive)
    imported={name:hashlib.sha256(data).hexdigest() for name,_,data in rows}
    if {k:v['sha256'] for k,v in review['files'].items()}!=imported:
        raise RuntimeError('Selected files differ from the reviewed file list')
    files=[]
    for name,original,data in rows:
        row=review['files'][name]
        if not row.get('license') or not row.get('basis'):raise RuntimeError('Incomplete per-file license review: '+name)
        dest=DEST/id/name;dest.parent.mkdir(parents=True,exist_ok=True);dest.write_bytes(data)
        files.append(dict(path=name,sourceSha256=hashlib.sha256(original).hexdigest(),sha256=imported[name],
                          modified=data!=original,license=row['license'],licenseBasis=row['basis']))
    manifest['components'].append(dict(source=spec['source'],archiveSha256=spec['archiveSha256'],version=spec['version'],
        license=spec['license'],id=id,reviewSha256=digest(spec['review']),files=files,excluded=excluded))
    manifest['importerSha256']=digest(Path(__file__))
    MANIFEST.write_text(json.dumps(manifest,indent=2)+'\n')
    verify()
    return len(files)


def checkout_rows(id,upstream):
    """Selected (name, original bytes, imported bytes) of a clean checkout of a replacement revision."""
    spec=REPLACEMENTS[id]
    def git(*args):return subprocess.check_output(['git','-C',str(upstream),*args],text=True)
    if git('rev-parse','HEAD').strip()!=spec['revision']:raise RuntimeError('Checkout is not the reviewed revision: '+id)
    if git('status','--porcelain','--untracked-files=no').strip():raise RuntimeError('Checkout has local changes: '+str(upstream))
    rows=[];excluded=[]
    for name in sorted(git('ls-files','-z').rstrip('\0').split('\0')):
        if not selected(id,name,spec['includes']):
            excluded.append(dict(path=name,reason=EXCLUDED.get(id+'/'+name,'Outside the reviewed source/build profile.')));continue
        src=upstream/name
        if src.is_symlink():raise RuntimeError('Unreviewed source symlink: '+str(src))
        original=src.read_bytes();rows.append((name,original,transform(id,name,original)))
    return rows,excluded


def candidate(id,upstream,destination):
    """Write a replacement's selected files to a review candidate outside Git, for the licence scan."""
    if destination.exists():raise RuntimeError('Refusing to replace an existing candidate')
    if destination.is_relative_to(ROOT):raise RuntimeError('Review candidates must be outside the repository')
    rows,excluded=checkout_rows(id,upstream)
    for name,_,data in rows:
        dest=destination/name;dest.parent.mkdir(parents=True,exist_ok=True);dest.write_bytes(data)
    spec=REPLACEMENTS[id]
    destination.with_suffix('.json').write_text(json.dumps(dict(component=id,source=spec['source'],revision=spec['revision'],
        version=spec['version'],files={name:hashlib.sha256(data).hexdigest() for name,_,data in rows},excluded=excluded),indent=2)+'\n')
    return len(rows)


def replace_component(id,upstream):
    """Replace one imported component by its reviewed replacement revision."""
    # The importer itself changes when a replacement is added; the snapshot
    # contents are verified first and the new importer hash is recorded below.
    verify(importer=False);spec=REPLACEMENTS[id]
    manifest=json.loads(MANIFEST.read_text())
    index=next(i for i,c in enumerate(manifest['components']) if c['id']==id)
    if manifest['components'][index].get('revision')==spec['revision']:raise RuntimeError('Component already at the revision: '+id)
    review=json.loads(spec['review'].read_text())
    if review.get('approved') is not True or review.get('revision')!=spec['revision']:
        raise RuntimeError('Revision has no matching completed license review: '+id)
    rows,excluded=checkout_rows(id,upstream)
    imported={name:hashlib.sha256(data).hexdigest() for name,_,data in rows}
    if {k:v['sha256'] for k,v in review['files'].items()}!=imported:
        raise RuntimeError('Selected files differ from the reviewed file list')
    files=[]
    for name,original,data in rows:
        row=review['files'][name]
        if not row.get('license') or not row.get('basis'):raise RuntimeError('Incomplete per-file license review: '+name)
        files.append(dict(path=name,sourceSha256=hashlib.sha256(original).hexdigest(),sha256=imported[name],
                          modified=data!=original,license=row['license'],licenseBasis=row['basis']))
    shutil.rmtree(DEST/id)
    for name,_,data in rows:
        dest=DEST/id/name;dest.parent.mkdir(parents=True,exist_ok=True);dest.write_bytes(data)
    old=manifest['components'][index]
    manifest['components'][index]=dict(source=spec['source'],revision=spec['revision'],version=spec['version'],
        license=spec['license'],id=id,reviewSha256=digest(spec['review']),files=files,excluded=excluded)
    manifest['importerSha256']=digest(Path(__file__))
    MANIFEST.write_text(json.dumps(manifest,indent=2)+'\n')
    # The summary of the initial review keeps only the components it still describes.
    summary=json.loads(SUMMARY.read_text())
    if id not in summary.get('replacedComponents',{}):
        summary['decisions']={k:v for k,v in summary['decisions'].items() if not k.startswith(id+'/')}
        summary['fileCount']-=len(old['files'])
    summary.setdefault('replacedComponents',{})[id]=dict(version=spec['version'],review=str(spec['review'].relative_to(ROOT)))
    SUMMARY.write_text(json.dumps(summary,indent=2)+'\n')
    verify()
    return len(files)


def stage():
    if STAGE.exists(): raise RuntimeError('Staging directory exists; review it before another import')
    components=[]
    for id,p in policy():
        source=p['path']
        if (source/'.git').exists():
            actual=subprocess.check_output(['git','-C',str(source),'rev-parse','HEAD'],text=True).strip()
            if actual!=p['revision']: raise RuntimeError('Changed upstream pin: '+id)
            names=subprocess.check_output(['git','-C',str(source),'ls-files','-z'],text=True).strip('\0').split('\0')
        else: names=[str(q.relative_to(source)) for q in source.rglob('*') if q.is_file()]
        rows=[];excluded=[]
        for name in sorted(names):
            if not selected(id,name,p['includes']): excluded.append(name);continue
            src=source/name
            if src.is_symlink(): raise RuntimeError('Review source symlink: '+str(src))
            dest=STAGE/id/name;dest.parent.mkdir(parents=True,exist_ok=True);shutil.copy2(src,dest)
            rows.append(dict(path=name,sourceSha256=digest(src),sha256=digest(dest)))
        entry={k:v for k,v in p.items() if k not in ['path','includes']}
        entry.update(id=id,files=rows,excluded=excluded)
        components.append(entry)
        print(id,len(rows),'files',flush=True)
    (MIGRATION/'dependency-stage.json').write_text(json.dumps(dict(schemaVersion=1,components=components),indent=2)+'\n')


def verify(importer=True):
    m=json.loads(MANIFEST.read_text())
    if importer and m['importerSha256']!=digest(Path(__file__)):raise RuntimeError('Dependency import policy changed without review')
    expected=set()
    for c in m['components']:
        for f in c['files']:
            name=c['id']+'/'+f['path'];expected.add(name);path=DEST/name
            if path.is_symlink() or not path.is_file() or digest(path)!=f['sha256']:
                raise RuntimeError('Unreviewed dependency source change: '+name)
    actual={str(p.relative_to(DEST)) for p in DEST.rglob('*') if p.is_file()}
    if actual!=expected: raise RuntimeError('Unreviewed dependency files: '+str(sorted(actual^expected)))
    return m


if __name__=='__main__':
    p=argparse.ArgumentParser();p.add_argument('action',choices=['stage','prepare','import','add','candidate','replace','verify'])
    p.add_argument('--candidate',type=Path);p.add_argument('--review',type=Path)
    p.add_argument('--component',choices=sorted(set(ARCHIVES)|set(REPLACEMENTS)));p.add_argument('--archive',type=Path)
    p.add_argument('--upstream',type=Path,help='clean checkout of the replacement revision (candidate, replace)');a=p.parse_args()
    if a.action=='stage':stage()
    elif a.action=='prepare':prepare(a.candidate.resolve())
    elif a.action=='import':import_reviewed(a.candidate.resolve(),a.review.resolve())
    elif a.action=='add':print(add_archive_component(a.component,a.archive.resolve()),'files imported')
    elif a.action=='candidate':print(candidate(a.component,a.upstream.resolve(),a.candidate.resolve()),'candidate files')
    elif a.action=='replace':print(replace_component(a.component,a.upstream.resolve()),'files imported')
    else:print(len(verify()['components']),'dependency snapshots verified')
