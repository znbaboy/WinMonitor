#!/usr/bin/env python3
"""Linux stand-in for the Windows SDK manifest tool (mt.exe): merges application manifests.
Called by the Windows App SDK build as: mt -nologo -manifest a.manifest b.manifest -out:merged.manifest
The first manifest is the base; the top-level elements of the others are appended to it."""
import sys
import xml.etree.ElementTree as ET

ASM = "urn:schemas-microsoft-com:asm.v1"
args = sys.argv[1:]
out = next(a[5:] for a in args if a.lower().startswith("-out:"))
inputs = []
take = False
for a in args:
    if a == "-manifest":
        take = True
        continue
    if a.startswith("-"):
        take = False
        continue
    if take:
        inputs.append(a)

ET.register_namespace("", ASM)
for prefix, uri in [("asmv3", "urn:schemas-microsoft-com:asm.v3"), ("winrtv1", "urn:schemas-microsoft-com:winrt.v1")]:
    ET.register_namespace(prefix, uri)

base = ET.parse(inputs[0])
root = base.getroot()
seen = {ET.tostring(c) for c in root}
for path in inputs[1:]:
    for child in ET.parse(path).getroot():
        key = ET.tostring(child)
        if child.tag == f"{{{ASM}}}assemblyIdentity" and root.find(f"{{{ASM}}}assemblyIdentity") is not None:
            continue
        if key not in seen:
            root.append(child)
            seen.add(key)
base.write(out, xml_declaration=True, encoding="UTF-8")
