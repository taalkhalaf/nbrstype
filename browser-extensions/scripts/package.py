import hashlib
from pathlib import Path
import sys
from zipfile import ZipFile, ZIP_DEFLATED

source, destination = map(Path, sys.argv[1:])
with ZipFile(destination, 'w', ZIP_DEFLATED) as archive:
    for file in sorted(source.rglob('*')):
        if file.is_file():
            archive.write(file, file.relative_to(source).as_posix())
with ZipFile(destination) as archive:
    assert archive.testzip() is None
    assert set(archive.namelist()) == {p.relative_to(source).as_posix() for p in source.rglob('*') if p.is_file()}
    for file in source.rglob('*'):
        if file.is_file():
            assert archive.read(file.relative_to(source).as_posix()) == file.read_bytes()
destination.with_suffix(destination.suffix + '.sha256').write_text(hashlib.sha256(destination.read_bytes()).hexdigest() + '  ' + destination.name + '\n')
