"""Generate unique fictional import examples in both supported file formats."""
import csv
import json
import uuid
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / 'frontend' / 'public' / 'import-samples' / 'v1'
KINDS = ['department', 'supplier', 'employee', 'product', 'purchase', 'leave', 'expense', 'task', 'policy', 'document']
COUNTS = [20, 80, 180, 180, 120, 100, 120, 100, 50, 50]
COLUMNS = ['version', 'kind', 'externalId', 'relatedExternalId', 'title', 'description', 'amount', 'quantity', 'ownerId', 'relatedRecordId', 'code', 'contactEmail', 'startOn', 'endOn', 'dueOn', 'occurredOn', 'reorderLevel', 'costCenter', 'jobTitle', 'reason', 'unit', 'phone', 'neededOn', 'category', 'priority']


def rows_for(kind, count, prefix, parents=None):
    rows = []
    for index in range(1, count + 1):
        key = f'{prefix}-{kind}-{index:04d}'
        data = {'title': f'{kind.title()} {index:04d} - {prefix}', 'description': f'Fictional {kind} record {index}, dataset {prefix}. Not a real person or company.'}
        if kind in ['department', 'supplier', 'product']:
            data['code'] = key.upper()
        if kind in ['employee', 'supplier']:
            data['contactEmail'] = f'{key}@example.test'
        if kind == 'department': data['costCenter'] = f'CC-{index:04d}'
        if kind == 'employee': data['jobTitle'] = ['Operations analyst', 'Accountant', 'Procurement specialist', 'Warehouse associate'][index % 4]
        if kind == 'supplier': data['phone'] = f'+1 202 555 {index:04d}'
        if kind == 'product': data.update(amount=round(5 + index * 1.25, 2), quantity=20 + index % 180, reorderLevel=10, unit=['box', 'piece', 'pack'][index % 3])
        if kind == 'purchase': data.update(amount=round(25 + index * 2.5, 2), quantity=1 + index % 12, neededOn='2027-02-01')
        if kind == 'leave': data.update(startOn='2027-01-11', endOn='2027-01-12', reason='Fictional planned leave')
        if kind == 'expense': data.update(amount=round(10 + index * 1.5, 2), occurredOn='2026-12-15', category=['Travel', 'Supplies', 'Training'][index % 3])
        if kind == 'task': data.update(dueOn='2027-02-15', priority=['low', 'normal', 'high'][index % 3])
        row = {'kind': kind, 'externalId': key, 'data': data}
        related = {'employee': 'department', 'product': 'supplier', 'purchase': 'product', 'leave': 'employee'}.get(kind)
        if parents and related:
            row['relatedExternalId'] = parents[related][(index - 1) % len(parents[related])]['externalId']
        rows.append(row)
    return rows


def write_pair(name, rows):
    json_path = OUT / f'{name}.json'
    json_path.write_text(json.dumps({'version': 1, 'rows': rows}, indent=2) + '\n', encoding='utf-8')
    with (OUT / f'{name}.csv').open('w', newline='', encoding='utf-8') as file:
        writer = csv.DictWriter(file, fieldnames=COLUMNS)
        writer.writeheader()
        for row in rows:
            writer.writerow({'version': 1, 'kind': row['kind'], 'externalId': row['externalId'], 'relatedExternalId': row.get('relatedExternalId', ''), **row['data']})
    for extension in ['csv', 'json']:
        assert (OUT / f'{name}.{extension}').stat().st_size < 2 * 1024 * 1024


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    dataset = uuid.uuid4().hex[:16]
    datasets = {}
    for kind in KINDS:
        datasets[kind] = rows_for(kind, 1000, f'm-{dataset}')
    parents = {}
    workspace = []
    for kind, count in zip(KINDS, COUNTS):
        parents[kind] = rows_for(kind, count, f'w-{dataset}', parents)
        workspace.extend(parents[kind])
    datasets['workspace'] = workspace
    all_rows = [row for rows in datasets.values() for row in rows]
    for field in ['externalId']:
        values = [row[field] for row in all_rows]
        assert len(values) == len(set(values))
    for field in ['title', 'code', 'contactEmail']:
        values = [row['data'][field] for row in all_rows if field in row['data']]
        assert len(values) == len(set(values))
    ids = {row['externalId'] for row in workspace}
    assert len(workspace) == 1000 and all(row.get('relatedExternalId', row['externalId']) in ids for row in workspace)
    for name, rows in datasets.items(): write_pair(name, rows)
    (OUT / 'manifest.json').write_text(json.dumps({'version': 1, 'datasetId': dataset, 'fictional': True, 'counts': {name: len(rows) for name, rows in datasets.items()}, 'workspaceModules': dict(zip(KINDS, COUNTS)), 'notes': 'CSV and JSON are equivalent representations. Standalone module samples have no dependencies. Workspace samples are linked and use separate IDs, titles, codes and emails. Re-run the generator for a new unique namespace.'}, indent=2) + '\n', encoding='utf-8')
    with zipfile.ZipFile(OUT / 'all-samples.zip', 'w', zipfile.ZIP_DEFLATED) as archive:
        for file in sorted(OUT.iterdir()):
            if file.suffix in ['.csv', '.json', '.md']: archive.write(file, file.name)
    print(f'Generated {len(all_rows)} unique records in 22 CSV/JSON sample files. Workspace: {len(workspace)} linked records. Dataset: {dataset}')


if __name__ == '__main__': main()
