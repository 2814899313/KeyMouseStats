"""Reproduce the embedded V3 catalog; emits C# literals, never edits the application.

Development only, Python standard library. No files or network are needed at runtime.
The normative set is TGHZ 2013 level one, NOT the unrelated GB2312 level-one set.
"""
import base64
import hashlib
import io
import json
import sys
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

TABLE = ('https://api.github.com/repos/cdtym/'
         'digital-table-of-general-standard-chinese-characters/git/blobs/'
         'a3189f407057f88f6bbcffbf7ee512115ec7a0d8')
FREQUENCY = ('https://lingua.mtsu.edu/chinese-computing/statistics/char/'
             'download.php?Which=MO')


def main():
    sys.stdout.reconfigure(encoding='utf-8')
    sys.stderr.reconfigure(encoding='utf-8')
    raw_table = base64.b64decode(json.load(urllib.request.urlopen(TABLE, timeout=90))['content'])
    ns = {'s': 'http://schemas.openxmlformats.org/spreadsheetml/2006/main'}
    with zipfile.ZipFile(io.BytesIO(raw_table)) as archive:
        strings = [''.join(node.itertext()) for node in
                   ET.fromstring(archive.read('xl/sharedStrings.xml')).findall('s:si', ns)]
        rows = ET.fromstring(archive.read('xl/worksheets/sheet1.xml')).findall('s:sheetData/s:row', ns)
        chars = []
        for row in rows[:3500]:
            cells = list(row)
            assert int(cells[0].find('s:v', ns).text) == len(chars) + 1
            chars.append(strings[int(cells[1].find('s:v', ns).text)])
    assert len(set(chars)) == 3500 and all(len(c) == 1 for c in chars)
    raw_frequency = urllib.request.urlopen(FREQUENCY, timeout=90).read()
    ranks = {}
    for line in raw_frequency.decode('gb18030').splitlines():
        fields = line.split('\t')
        if len(fields) >= 3 and fields[0].isdigit() and len(fields[1]) == 1:
            ranks[fields[1]] = int(fields[0])
    missing = [c for c in chars if c not in ranks]
    # The 2004 corpus predates the 2013 standard: 啰 has no observation.
    # Zero-observation characters follow the ranked set in normative stroke order.
    assert missing == ['啰'], 'Review changes to the source data: ' + repr(missing)
    ordered = ''.join(sorted(chars, key=lambda c: ranks.get(c, 10**9)))
    sys.stdout.reconfigure(encoding='utf-8')
    print('table SHA256:', hashlib.sha256(raw_table).hexdigest())
    print('frequency SHA256:', hashlib.sha256(raw_frequency).hexdigest())
    print('catalog UTF-8 SHA256:', hashlib.sha256(ordered.encode()).hexdigest())
    for index in range(0, len(ordered), 50):
        print('            "' + ordered[index:index + 50] + '"' + (';' if index == 3450 else ' +'))


if __name__ == '__main__':
    main()
