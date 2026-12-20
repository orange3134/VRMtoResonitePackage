import importlib.util
import json
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest import mock
from test_structure import fixtures

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('batch_review', ROOT / 'scripts/check-converted-batch.py')
batch = importlib.util.module_from_spec(spec)
spec.loader.exec_module(batch)


class BatchReviewTests(unittest.TestCase):
    def setUp(self):
        scratch = ROOT / '.tmp_verify'
        scratch.mkdir(exist_ok=True)
        self.temp = tempfile.TemporaryDirectory(dir=scratch)
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.source = self.root / 'avatar.unitypackage'
        self.source.write_bytes(b'self authored source')
        self.package = self.root / 'avatar.resonitepackage'
        self.package.write_bytes(b'self authored output')
        unity, self.converted = fixtures()
        self.converted['packageSha256'] = batch.comparison.sha256(self.package)
        self.expected, self.actual, self.coverage = [self.root / name for name in ('expected.json', 'actual.json', 'coverage.json')]
        for p in (self.expected, self.actual): batch.write(p, unity)
        self.case = dict(caseId='example', status='passed', inputPath=str(self.source),
                         inputSha256=batch.comparison.sha256(self.source), outputPackage=str(self.package),
                         packageSha256=self.converted['packageSha256'])
        baseline = dict(id='example', inputPath=str(self.source), inputSha256=self.case['inputSha256'],
                        expectedSha256=batch.comparison.sha256(self.expected))
        batch.write(self.coverage, dict(cases=[baseline]))
        self.case['unityComparison'] = dict(status='matched', expectedPath=str(self.expected),
            expectedSha256=baseline['expectedSha256'], actualPath=str(self.actual), actualSha256=batch.comparison.sha256(self.actual),
            inputPath=str(self.source), inputSha256=self.case['inputSha256'], sourceCoveragePath=str(self.coverage),
            sourceCoverageSha256=batch.comparison.sha256(self.coverage))

    def check(self):
        def capture(command, **kwargs):
            batch.write(Path(command[-1]), self.converted)
            return subprocess.CompletedProcess(command, 0)
        with mock.patch.object(batch.subprocess, 'run', side_effect=capture):
            return batch.check_case(self.case, self.root / 'output', self.root / 'dump.dll', 10)

    def test_trace_digest_checked_and_saved_in_evidence(self):
        trace = self.root / 'merges.json'
        batch.write(trace, dict(format='resopon.modular-avatar-merges', schemaVersion=1,
                                packageSha256=self.case['packageSha256'], warnings=[], entries=[]))
        self.case.update(mergeTracePath=str(trace), mergeTraceSha256=batch.comparison.sha256(trace))
        result = self.check()
        evidence = batch.comparison.snapshot_check.load(Path(result['comparisonPath']))['inputs']
        self.assertEqual(self.case['mergeTraceSha256'], evidence['mergeTrace']['sha256'])
        trace.write_bytes(b'{}')
        with self.assertRaisesRegex(ValueError, 'checksum changed'):
            batch.comparison.read_merge_capture(self.case)

    def test_merge_table_escapes_source_and_saved_paths(self):
        report = dict(transforms=[dict(sourceId='r/1', sourcePath=['<Coat>', 'Bone'])],
                      mergeTrace={'r/1': dict(action='merged', targetPath=['A&B', 'Bone'],
                                              target='r/2/1', evidence='model-guid')})
        batch.write_merge_table(self.root, report)
        html = (self.root / 'merges.html').read_text(encoding='utf-8')
        self.assertIn('&lt;Coat&gt; / Bone', html)
        self.assertIn('A&amp;B / Bone', html)
        self.assertIn('r/2/1', html)

    def test_unmapped_root_keeps_coverage_gap_without_a_difference(self):
        self.case['unityComparison']['status'] = 'different'
        result = self.check()
        self.assertEqual('captured', result['captureStatus'])
        self.assertEqual('matched', result['parserStatus'])
        self.assertEqual('no-differences', result['status'])
        self.assertEqual(1, result['summary']['unmappedSources'])

    def test_confirmed_omissions_do_not_hide_unsupported_shapes(self):
        case = dict(caseId='example', status='matched-covered-fields', parserStatus='matched',
                    comparisonPath='comparison.json', summary=dict(projectedSources=2,
                        colliderProjections={'unsupported-plane': 1, 'sphere': 1}))
        batch.write_index(self.root, dict(cases=[case], conversionGitHead='test', summary={case['status']: 1}))
        html = (self.root / 'index.html').read_text(encoding='utf-8')
        self.assertIn('独立スロットなし', html)
        self.assertIn('物理形状の変換対象外 平面 × 1', html)
        self.assertNotIn('物理形状の変換対象外 sphere', html)

    def test_batch_cli_applies_mapping_only_to_the_named_case(self):
        other = dict(self.case, caseId='other')
        # Both registered cases select the same input. Only the first mapping was reviewed.
        records = batch.comparison.snapshot_check.load(self.coverage)['cases']
        combined = self.root / 'both.json'
        batch.write(combined, dict(cases=records + [dict(records[0], id='other')]))
        self.case['unityComparison'].update(sourceCoveragePath=str(combined),
                                            sourceCoverageSha256=batch.comparison.sha256(combined))
        registry = self.root / 'registry.json'
        batch.write(registry, dict(cases=[dict(id=key) for key in ('example', 'other')]))
        source_report = self.root / 'batch.json'
        batch.write(source_report, dict(status='passed', cases=[self.case, other], gitHead='test', converterSha256='test',
                                        registrySha256=batch.comparison.sha256(registry)))
        mapping = self.root / 'mapping.json'
        batch.write(mapping, dict(unitySha256=batch.comparison.sha256(self.expected),
                                  packageSha256=self.case['packageSha256'], transforms={'r': 'r'}))
        dump = self.root / 'dump.dll'
        dump.touch()
        output = self.root / 'review'
        args = ['batch', str(source_report), '--output', str(output), '--dump', str(dump),
                '--mapping', 'example', str(mapping)]
        def capture(command, **kwargs):
            batch.write(Path(command[-1]), self.converted)
            return subprocess.CompletedProcess(command, 0)
        with mock.patch('sys.argv', args), mock.patch.object(batch.subprocess, 'run', side_effect=capture):
            self.assertEqual(1, batch.main())
        report = batch.comparison.snapshot_check.load(output / 'report.json')
        self.assertEqual(['matched-covered-fields', 'no-differences'], [c['status'] for c in report['cases']])
        self.assertEqual('no-differences', report['status'])
        html = (output / 'index.html').read_text(encoding='utf-8')
        self.assertIn('差分なし', html)
        self.assertNotIn('要確認', html)
        self.assertIn('other/comparison.json', html)

    def test_uncaptured_unity_still_dumps_but_never_matches(self):
        self.case['unityComparison'] = dict(status='not-captured', reason='Missing script')
        result = self.check()
        self.assertEqual('captured', result['captureStatus'])
        self.assertEqual('not-compared', result['status'])
        self.assertEqual('Missing script', result['unityReason'])

    def test_external_dependency_scope_cannot_prove_archive_conversion(self):
        self.case['unityComparison']['dependencyScope'] = 'archive plus project dependencies'
        result = self.check()
        self.assertEqual('captured', result['captureStatus'])
        self.assertEqual('not-compared', result['status'])

    def test_null_bones_are_reported_even_without_unity_baseline(self):
        self.case['unityComparison'] = dict(status='not-captured')
        component = self.converted['slots'][-1]['components'][0]
        component['bones'][0] = dict(target=None, status='null', serializedId=None)
        component['slotReferences'] = component['slotReferences'][1:]
        result = self.check()
        self.assertEqual('captured', result['captureStatus'])
        self.assertEqual({'null': 1, 'resolved': 1}, result['boneReferenceStatuses'])
        self.assertEqual('not-compared', result['status'])

    def test_changed_package_fails_before_capture(self):
        self.package.write_bytes(b'changed')
        result = self.check()
        self.assertEqual('failed', result['status'])
        self.assertEqual('not-run', result['captureStatus'])

    def test_vrm_capture_failure_preserves_separate_parser_result(self):
        self.case['unityComparison'] = dict(status='different', projection='vrm-humanoid', parserStatus='matched')
        self.package.write_bytes(b'changed')
        result = self.check()
        self.assertEqual(('failed', 'matched'), (result['status'], result['parserStatus']))

    def test_zero_registered_cases_cannot_be_reported_as_matched(self):
        registry, report, output = (self.root / name for name in ('registry.json', 'batch.json', 'review'))
        batch.write(registry, dict(cases=[]))
        batch.write(report, dict(status='passed', cases=[], gitHead='test', converterSha256='test',
                                 registrySha256=batch.comparison.sha256(registry)))
        with mock.patch('sys.argv', ['batch', str(report), '--output', str(output), '--dump', str(self.package)]):
            with self.assertRaises(SystemExit) as error:
                batch.main()
        self.assertEqual(2, error.exception.code)
        self.assertFalse(output.exists())

    def test_changed_baseline_is_not_compared(self):
        self.expected.write_bytes(b'changed')
        result = self.check()
        self.assertEqual('failed', result['status'])
        self.assertIn('Unity baseline', result['error'])

    def test_changed_coverage_is_not_compared(self):
        self.coverage.write_bytes(b'changed')
        result = self.check()
        self.assertEqual('failed', result['status'])
        self.assertIn('Coverage manifest', result['error'])

    def test_conversion_failure_is_not_inspection_success(self):
        self.case.update(status='failed', error='inspect failed')
        result = self.check()
        self.assertEqual('not-run', result['captureStatus'])
        self.assertEqual('not-compared', result['status'])
