"""Index installed Autodesk XML documentation; no external packages or code downloads."""
import argparse
import hashlib
import json
import re
import xml.etree.ElementTree as ET
from datetime import datetime, timezone
from pathlib import Path

def plain(node):
    if node is None:
        return ''
    parts = [node.text or '']
    for child in node:
        if child.tag in ('see', 'seealso'):
            parts.append(child.get('cref', '').removeprefix('T:').removeprefix('M:'))
        elif child.tag in ('paramref', 'typeparamref'):
            parts.append(child.get('name', ''))
        else:
            parts.append(plain(child))
        parts.append(child.tail or '')
        if child.tag in ('para', 'code', 'item'):
            parts.append(' ')
    return re.sub(r'\s+', ' ', ''.join(parts)).strip()

def build(source, year):
    members, sources = [], []
    for file in sorted(source.glob('RevitAPI*.xml')):
        doc = ET.parse(file).getroot()
        assembly = doc.findtext('assembly/name') or file.stem
        count = 0
        for item in doc.findall('members/member'):
            identity = item.get('name', '')
            if not identity:
                continue
            members.append({
                'id': identity, 'kind': {'T':'type','M':'method','P':'property','F':'field','E':'event'}.get(identity[:1], 'other'),
                'assembly': assembly, 'summary': plain(item.find('summary'))[:12000],
                'remarks': plain(item.find('remarks'))[:24000],
                'returns': plain(item.find('returns'))[:8000],
                'parameters': [{'name':p.get('name',''),'description':plain(p)[:8000]} for p in item.findall('param')],
                'exceptions': [{'type':p.get('cref',''),'description':plain(p)[:8000]} for p in item.findall('exception')],
                'example': plain(item.find('example'))[:24000],
            })
            count += 1
        sources.append({'assembly':assembly,'file':str(file.resolve()),'sha256':hashlib.sha256(file.read_bytes()).hexdigest(),'members':count})
    if not sources:
        raise ValueError('No installed RevitAPI*.xml documentation found')
    return {'schemaVersion':1,'year':year,'builtUtc':datetime.now(timezone.utc).isoformat(),'sources':sources,'members':members}

if __name__ == '__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source',type=Path,required=True)
    parser.add_argument('--output',type=Path,required=True)
    parser.add_argument('--year',type=int,choices=range(2022,2028),required=True)
    args=parser.parse_args()
    result=build(args.source,args.year)
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(result,ensure_ascii=False,separators=(',',':')),encoding='utf-8')
    print(json.dumps({'year':args.year,'sources':len(result['sources']),'members':len(result['members']),'output':str(args.output)},ensure_ascii=False))
