"""Synthetic structures only; no avatar assets or engine required."""
import copy
import hashlib
import importlib.util
import json
import math
import sys
from pathlib import Path
import tempfile
import unittest
from unittest import mock
from types import SimpleNamespace

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "scripts"))
spec = importlib.util.spec_from_file_location('structure', ROOT / 'scripts/compare-converted-structure.py')
comparison = importlib.util.module_from_spec(spec)
spec.loader.exec_module(comparison)
spec = importlib.util.spec_from_file_location('runner', ROOT / 'scripts/check-converted-avatar.py')
runner = importlib.util.module_from_spec(spec)
spec.loader.exec_module(runner)


def fixtures(names=('Bone', 'Mesh')):
    reference = {'guid': 'a' * 32, 'fileId': '1'}
    transforms, slots = [], []
    for index, name in enumerate(('Avatar', *names)):
        sid = 'r' if index == 0 else 'r/' + str(index - 1)
        parent = '' if index == 0 else 'r'
        transforms.append(dict(id=sid, parent=parent, name=name, path='' if not parent else name,
                               type='UnityEngine.Transform', source=reference.copy(), originalSource=reference.copy(),
                               siblingIndex=max(0, index - 1), activeSelf=True, activeInHierarchy=True,
                               localPosition=dict(x=0., y=0., z=0.), localRotation=dict(x=0., y=0., z=0., w=1.),
                               localScale=dict(x=1., y=1., z=1.)))
        slots.append(dict(id=sid, parent=parent or None, siblingIndex=max(0, index - 1),
                          path=['Avatar', name] if parent else ['Avatar'], serializedId='saved:' + sid,
                          tag='', activeSelf=True, activeInHierarchy=True, localPosition=[0, 0, 0],
                          localRotation=[0, 0, 0, 1], localScale=[1, 1, 1], components=[]))
    renderer = dict(id='r/1/c:UnityEngine.SkinnedMeshRenderer:0', transform='r/1', path=names[1],
                    type='UnityEngine.SkinnedMeshRenderer', source=reference.copy(), originalSource=reference.copy(),
                    activeSelf=True, activeInHierarchy=True, mesh=reference.copy(), materials=[],
                    rootBone='r/0', bones=['r/0', 'r/1'], blendShapes=[])
    refs = [dict(target=sid, status='resolved', serializedId='saved:' + sid) for sid in ['r/0', 'r/1']]
    slots[-1]['components'] = [dict(id='r/1:0', type='[FrooxEngine]FrooxEngine.SkinnedMeshRenderer',
                                   enabled=True, bones=refs, rigBones=None, blendShapeWeights=[],
                                   slotReferences=[dict(field='Bones[' + str(i) + ']', target=r['target']) for i, r in enumerate(refs)])]
    unity = dict(format='resopon.unity-reference', schemaVersion=2, projection='unity-resolved-prefab',
                 prefabGuid='b' * 32, sections=dict(transforms=transforms, renderers=[renderer], physBones=[], colliders=[]))
    converted = dict(format='resopon.converted-structure', schemaVersion=1, packageSha256='a' * 64, slots=slots)
    unity['skinSizes'] = [dict(rendererId=renderer['id'], weightedVertices=3, sizeMeters=dict(x=.3, y=.1, z=.2))]
    palette = dict(names=['First', 'Second'], used=[0, 1])
    unity['skinBindings'] = [dict(rendererId=renderer['id'], **copy.deepcopy(palette))]
    slots[-1]['components'][0]['skinSize'] = dict(weightedVertices=4, sizeMeters=[.1, .2, .3], bindings=palette)
    return unity, converted


def remap_slots(converted, changes):
    for slot in converted['slots']:
        slot['id'] = changes.get(slot['id'], slot['id'])
        slot['parent'] = changes.get(slot['parent'], slot['parent'])
        slot['siblingIndex'] = int(slot['id'].split('/')[-1]) if slot['parent'] else 0
        for index, component in enumerate(slot['components']):
            component['id'] = slot['id'] + ':' + str(index)
            for ref in component['slotReferences'] + (component['bones'] or []):
                ref['target'] = changes.get(ref['target'], ref['target'])
    converted['slots'].sort(key=lambda slot: tuple(int(i) for i in slot['id'].split('/')[1:]))


def sphere_fixture():
    unity, converted = fixtures()
    renderer, = unity['sections']['renderers']
    renderer.update(type='UnityEngine.MeshRenderer', id='r/1/c:UnityEngine.MeshRenderer:0',
                    mesh={'guid': '0000000000000000e000000000000000', 'fileId': '10207'}, bones=[], rootBone='')
    del unity['skinSizes'], unity['skinBindings']
    component, = converted['slots'][-1]['components']
    component.update(type='[FrooxEngine]FrooxEngine.MeshRenderer', bones=None, blendShapeWeights=None, slotReferences=[])
    return unity, converted, component


class RigComparisonTests(unittest.TestCase):
    def setUp(self):
        self.unity, self.converted = fixtures(('Hips', 'Coat'))
        root, hips, coat = self.converted['slots']
        wrapper = dict(hips, path=['Avatar', 'CenteredRoot'], serializedId='center', components=[])
        remap_slots(self.converted, {'r/0': 'r/0/0', 'r/1': 'r/0/1'})
        for slot in (hips, coat):
            slot['parent'] = 'r/0'
            slot['path'].insert(1, 'CenteredRoot')
        self.converted['slots'].insert(1, wrapper)
        self.skin, = coat['components']
        self.rig = {'Hips': self.skin['bones'][0].copy()}
        root['components'].append(dict(id='r:0', type='[FrooxEngine]FrooxEngine.BipedRig',
                                       bones=None, rigBones=self.rig, slotReferences=[]))
        self.renderer, = self.unity['sections']['renderers']

    def add_source(self, parent, name):
        transforms = self.unity['sections']['transforms']
        index = sum(t['parent'] == parent for t in transforms)
        path = next(t['path'] for t in transforms if t['id'] == parent)
        sid = parent + '/' + str(index)
        transforms.append(dict(transforms[1], id=sid, parent=parent, siblingIndex=index,
                               path=path + '/' + name if path else name, name=name))
        return sid

    def add_slot(self, parent, name):
        slots = self.converted['slots']
        index = sum(s['parent'] == parent for s in slots)
        path = next(s['path'] for s in slots if s['id'] == parent)
        sid = parent + '/' + str(index)
        slots.append(dict(slots[2], id=sid, parent=parent, path=path + [name], siblingIndex=index,
                          components=[], serializedId='saved:' + sid))
        return sid

    def compare(self):
        return comparison.compare(self.unity, self.unity, self.converted)

    def make_trace(self):
        armature = self.add_source('r/1', 'Armature')
        hips = self.add_source(armature, 'Hips')
        ribbon = self.add_source(hips, 'Ribbon')
        tip = self.add_source(ribbon, 'Tip')
        saved_ribbon = self.add_slot('r/0/0', 'Ribbon')
        saved_tip = self.add_slot(saved_ribbon, 'Tip')
        self.renderer['bones'][0] = ribbon
        self.skin['bones'][0].update(target=saved_ribbon, serializedId='saved:' + saved_ribbon)
        entries = []
        for action, sid, target in [('merged', hips, 'r/0/0'), ('reparented', ribbon, saved_ribbon),
                                    ('descendant', tip, saved_tip)]:
            path = next(t['path'] for t in self.unity['sections']['transforms'] if t['id'] == sid).split('/')
            slot = next(s for s in self.converted['slots'] if s['id'] == target)
            entries.append(dict(index=len(entries)+1, action=action, sourceGuid='a'*32,
                                sourcePath=['RootNode']+path, target=target, targetPath=slot['path'][1:],
                                destinationPath=['Hips'] if action == 'merged' else path))
        return dict(format='resopon.modular-avatar-merges', schemaVersion=1,
                    packageSha256=self.converted['packageSha256'], warnings=[], entries=entries)

    def traced(self, trace):
        return comparison.compare(self.unity, self.unity, self.converted, merge_trace=trace)

    def prefab_parser(self, planned=(), model=(), scripts=None):
        parser = copy.deepcopy(self.unity)
        records = parser['transformOrigins'] = {
            t['id']: dict(key='key:' + t['id'], owner='go:' + t['id'], model=t['id'] in model,
                          planned=t['id'] in planned, components=[]) for t in parser['sections']['transforms']}
        for sid, script in (scripts or {}).items():
            records[sid]['components'].append(dict(classId=114, script=script))
        return parser

    def compare_import(self, bindings, planned=(), added=(), model=(), scripts=None):
        parser = self.prefab_parser(planned, model, scripts)
        records = parser['transformOrigins']
        origins = {s['id']: dict(path=s['path'][1:], keys=[], owners=[])
                   for s in self.converted['slots'] if s['id'] not in added}
        for source, target in bindings:
            origins[target]['keys'].append(records[source]['key'])
        trace = dict(format='resopon.modular-avatar-merges', schemaVersion=1,
                     packageSha256=self.converted['packageSha256'], warnings=[], entries=[],
                     origins=origins, added=list(added))
        return comparison.compare(self.unity, parser, self.converted, merge_trace=trace)

    def test_prefab_identity_verifies_namesakes_independently_of_order(self):
        twins = [self.add_source('r/0', 'Twin') for _ in range(2)]
        slots = [self.add_slot('r/0/0', 'Twin') for _ in range(2)]
        report = self.compare_import(zip(twins, slots))
        self.assertEqual('matched', report['siblingOrders'][-1]['status'])
        self.assertEqual(0, report['summary']['unmappedSources'])
        swapped = self.compare_import(zip(twins, reversed(slots)))
        self.assertIn('sibling-order', [d['kind'] for d in swapped['differences']])
        ambiguous = self.compare_import([(twins[0], slot) for slot in slots])
        self.assertEqual('unverified', ambiguous['siblingOrders'][-1]['status'])

    def test_unique_name_cannot_overrule_a_contradictory_binding(self):
        report = self.compare_import([('r/0', 'r/0/1')])
        self.assertIn('prefab-identity', [d['kind'] for d in report['differences']])

    def test_missing_ma_leaf_cannot_be_projected_as_a_settings_object(self):
        leaf = self.add_source('r/0', 'Accessory')
        for script in (comparison.evidence.MERGE_ARMATURE, comparison.evidence.BONE_PROXY):
            report = self.compare_import([], scripts={leaf: script})
            self.assertNotIn(leaf, report['projections'])
            self.assertEqual(1, report['summary']['unmappedSources'])

    def make_proxy(self, parent):
        source = self.add_source(parent, 'Accessory')
        saved = self.add_slot('r/0/0', 'Accessory')
        origins = {s['id']: dict(path=s['path'][2:], keys=[], owners=[]) for s in self.converted['slots']}
        path = self.unity['sections']['transforms'][-1]['path'].split('/')
        entry = dict(index=1, action='proxy', sourceGuid='a'*32, sourcePath=path,
                     target=saved, targetPath=['CenteredRoot', 'Hips', 'Accessory'],
                     destinationPath=['Hips'], plannedParent='r/0/0', plannedParentPath=['CenteredRoot', 'Hips'])
        trace = dict(format='resopon.modular-avatar-merges', schemaVersion=1, origins=origins, added=[],
                     packageSha256=self.converted['packageSha256'], entries=[entry], warnings=[])
        return source, saved, trace, entry

    def test_proxy_requires_the_planned_parent_even_when_source_parent_is_not_traced(self):
        source, saved, trace, entry = self.make_proxy('r/1')
        report = self.traced(trace)
        self.assertEqual(saved, report['mergeTrace'][source]['target'])
        self.assertFalse(report['differences'] or report['unverified'])
        entry.update(plannedParent='r/0/1', plannedParentPath=['CenteredRoot', 'Coat'], destinationPath=['Coat'])
        self.assertIn('proxy-parent', [d['kind'] for d in self.traced(trace)['differences']])
        entry['plannedParent'] = None
        self.assertIn('proxy-parent', [d['kind'] for d in self.traced(trace)['unverified']])
        entry['action'] = 'reparented'
        self.assertIn('merge-parent', [d['kind'] for d in self.traced(trace)['unverified']])

    def test_top_level_proxy_checks_the_planned_parent_instead_of_the_original_root(self):
        source, saved, trace, entry = self.make_proxy('r')
        report = self.traced(trace)
        self.assertEqual(saved, report['mergeTrace'][source]['target'])
        self.assertFalse(report['differences'] or report['unverified'])
        entry.update(plannedParent='r/0/1', plannedParentPath=['CenteredRoot', 'Coat'], destinationPath=['Coat'])
        self.assertIn('proxy-parent', [d['kind'] for d in self.traced(trace)['differences']])

    def test_authored_top_level_proxy_requires_its_prefab_identity(self):
        source, saved, trace, entry = self.make_proxy('r')
        entry['sourceGuid'] = None
        parser = self.prefab_parser(planned=[source], scripts={source: comparison.evidence.BONE_PROXY})
        trace['origins'][saved]['keys'] = ['key:' + source]
        report = comparison.compare(self.unity, parser, self.converted, merge_trace=trace)
        self.assertFalse(report['differences'] or report['unverified'])
        self.assertEqual(saved, report['mergeTrace'][source]['target'])
        trace['origins'][saved]['keys'].clear()
        missing = comparison.compare(self.unity, parser, self.converted, merge_trace=trace)
        self.assertNotIn(source, missing['mergeTrace'])
        self.assertIn('merge-armature', [u['kind'] for u in missing['unverified']])

    def test_planned_or_model_child_is_never_an_empty_prefab_group(self):
        group = self.add_source('r/0', 'Controls')
        child = self.add_source(group, 'Marker')
        report = self.compare_import([])
        self.assertEqual('prefab-group', report['projections'][group]['role'])
        self.assertEqual('empty-transform', report['projections'][child]['role'])
        for protected in (dict(planned=[child]), dict(model=[child])):
            self.assertEqual(2, self.compare_import([], **protected)['summary']['unmappedSources'])
        self.renderer['bones'][0] = child
        self.assertEqual({}, self.compare_import([])['projections'])

    def test_projection_preserves_order_checks_and_unknown_setup_slots(self):
        self.add_source('r/0', 'First')
        marker = self.add_source('r/0', 'Marker')
        self.add_source('r/0', 'Last')
        self.add_slot('r/0/0', 'Last')
        self.add_slot('r/0/0', 'First')
        unknown = self.add_slot('r/0/0', 'Helper')
        report = self.compare_import([], added=[unknown])
        self.assertEqual('different', report['siblingOrders'][-1]['status'])
        self.assertIn(marker, report['siblingOrders'][-1]['projectedOut'])
        self.assertIn(unknown, [s['id'] for s in report['unmappedSlots']])
        self.assertEqual('unverified', self.compare_import([], planned=[marker])['siblingOrders'][-1]['status'])
        with self.assertRaisesRegex(ValueError, 'import evidence'):
            self.compare_import([], added=['r/999'])

    def test_root_bone_only_is_reported_separately_from_skin_targets(self):
        anchor = self.add_source('r/0', 'Bounds')
        self.renderer['rootBone'] = anchor
        projection = self.compare_import([])['projections'][anchor]
        self.assertEqual('bounds-anchor', projection['role'])
        self.assertEqual([self.renderer['id']], projection['rootBoneFor'])
        self.renderer['bones'][1] = anchor
        self.assertNotIn(anchor, self.compare_import([])['projections'])

    def test_merge_trace_resolves_moved_bones_and_checks_the_saved_skin(self):
        trace = self.make_trace()
        result = self.traced(trace)
        self.assertEqual([], result['differences'])
        self.assertEqual(3, result['summary']['tracedSources'])
        self.assertEqual(2, result['summary']['tracedSlots'])
        self.assertEqual(1, result['summary']['unmappedSources'])
        self.assertEqual({'matched': 1}, result['summary']['boneTargets'])
        self.skin['bones'][0] = self.skin['bones'][1].copy()
        self.assertIn('bone-target', [d['kind'] for d in self.traced(trace)['differences']])

    def test_moved_branch_checks_renderer_ownership_and_extra_renderers(self):
        trace = self.make_trace()
        sid = 'r/1/0/0/0'
        target = trace['entries'][1]['target']
        slot = next(s for s in self.converted['slots'] if s['id'] == target)
        slot['components'].append(dict(id=target + ':0', type='[FrooxEngine]FrooxEngine.MeshRenderer',
                                       enabled=True, bones=None, rigBones=None, slotReferences=[], hasGeometry=True))
        self.assertIn('renderer-count', [d['kind'] for d in self.traced(trace)['differences']])
        renderer = dict(self.renderer, id=sid + '/c:UnityEngine.MeshRenderer:0', transform=sid,
                        path='Coat/Armature/Hips/Ribbon', type='UnityEngine.MeshRenderer', rootBone='', bones=[])
        self.unity['sections']['renderers'].append(renderer)
        self.unity['emptyMeshRenderers'] = []
        report = self.traced(trace)
        self.assertEqual(target + ':0', report['renderers'][-1]['targetComponent'])
        self.assertEqual('matched', report['renderers'][-1]['geometryStatus'])
        self.assertFalse(report['differences'])
        slot['components'].clear()
        self.assertIn('renderer-count', [d['kind'] for d in self.traced(trace)['differences']])

    def test_merge_trace_rejects_wrong_package_or_saved_path(self):
        trace = self.make_trace()
        with mock.patch.dict(trace, packageSha256='b'*64), self.assertRaisesRegex(ValueError, 'different package'):
            self.traced(trace)
        trace['entries'][0]['targetPath'] = ['Other']
        with self.assertRaisesRegex(ValueError, 'ID/path mismatch'):
            self.traced(trace)

    def test_merge_trace_does_not_claim_ambiguous_or_foreign_sources(self):
        trace = self.make_trace()
        duplicate = dict(trace['entries'][0], index=4)
        trace['entries'].append(duplicate)
        trace['entries'][1]['sourceGuid'] = 'b'*32
        trace['entries'][2].update(target=None, targetPath=None)
        result = self.traced(trace)
        self.assertEqual({}, result['mergeTrace'])
        self.assertEqual(3, sum(u['kind'] == 'merge-armature' for u in result['unverified']))
        self.assertGreater(result['summary']['unmappedSlots'], 2)

    def test_merge_trace_requires_parser_parity_and_independent_placement(self):
        trace = self.make_trace()
        result = comparison.compare(self.unity, None, self.converted, merge_trace=trace)
        self.assertEqual({}, result['mergeTrace'])
        trace['entries'][0]['sourceGuid'] = None
        trace['entries'][1]['sourceGuid'] = None
        result = self.traced(trace)
        self.assertEqual('placed-path', result['mergeTrace']['r/1/0/0']['evidence'])
        self.add_slot('r/0', 'Coat')
        self.assertNotIn('r/1/0/0', self.traced(trace)['mergeTrace'])

    def test_unpacked_merge_requires_matching_model_under_the_same_placement(self):
        trace = self.make_trace()
        self.renderer['mesh']['guid'] = 'b'*32
        entry = trace['entries'][0]
        entry['sourceGuid'] = 'b'*32
        entry['sourcePath'] = ['Avatar', 'Coat', 'RootNode', 'Armature', 'Hips']
        result = self.traced(trace)
        self.assertEqual('prefab-mesh-guid', result['mergeTrace']['r/1/0/0']['evidence'])
        self.renderer['mesh']['guid'] = 'c'*32
        self.assertNotIn('r/1/0/0', self.traced(trace)['mergeTrace'])

    def test_merge_trace_checks_destination_and_single_child_parent(self):
        trace = self.make_trace()
        trace['entries'][0].update(target='r/0/1', targetPath=['CenteredRoot', 'Coat'])
        self.assertIn('merge-target', [d['kind'] for d in self.traced(trace)['differences']])
        trace['entries'][0].update(target='r/0/0', targetPath=['CenteredRoot', 'Hips'])
        target = self.add_slot('r/0/1', 'Tip')
        trace['entries'][2].update(target=target, targetPath=['CenteredRoot', 'Coat', 'Tip'])
        self.assertIn('merge-parent', [d['kind'] for d in self.traced(trace)['differences']])

    def test_merge_destination_with_import_wrappers_requires_matching_origin(self):
        trace = self.make_trace()
        entry = trace['entries'][0]
        entry['destinationPath'] = ['Avatar', 'Body', 'RootNode', 'Hips']
        source = 'r/1/0/0'
        missing = self.traced(trace)
        self.assertNotIn(source, missing['mergeTrace'])
        self.assertIn('merge-target', [u['kind'] for u in missing['unverified']])
        trace['added'] = []
        trace['origins'] = {s['id']: dict(path=s['path'][2:], keys=[], owners=[])
                            for s in self.converted['slots']}
        trace['origins'][entry['target']]['path'] = entry['destinationPath'].copy()
        self.assertIn(source, self.traced(trace)['mergeTrace'])
        entry['destinationPath'][-1] = 'Other'
        mismatch = self.traced(trace)
        self.assertNotIn(source, mismatch['mergeTrace'])
        self.assertIn('merge-target', [d['kind'] for d in mismatch['differences']])

    def test_merge_trace_checks_relative_order_after_reparenting(self):
        trace = self.make_trace()
        self.add_source('r/1/0/0', 'Flower')
        target = self.add_slot('r/0/0', 'Flower')
        trace['entries'].append(dict(trace['entries'][1], index=4,
                                     sourcePath=['Coat', 'Armature', 'Hips', 'Flower'],
                                     target=target, targetPath=['CenteredRoot', 'Hips', 'Flower']))
        self.assertEqual('matched', self.traced(trace)['siblingOrders'][-1]['status'])
        ribbon, tip, flower = trace['entries'][1:]
        changes = {ribbon['target']: target, target: ribbon['target'], tip['target']: target + '/0'}
        remap_slots(self.converted, changes)
        for entry in (ribbon, tip, flower):
            entry['target'] = changes[entry['target']]
        self.assertIn('sibling-order', [d['kind'] for d in self.traced(trace)['differences']])

    def test_numbered_root_requires_distinct_rig_anchors_and_all_branches(self):
        for slot in self.converted['slots']:
            slot['path'][0] = 'Avatar 2'
        self.assertIsNone(self.compare()['transforms'][0]['target'])
        self.rig['Head'] = self.skin['bones'][1].copy()
        self.assertEqual('r', self.compare()['transforms'][0]['target'])
        self.add_source('r', 'Missing')
        self.assertIsNone(self.compare()['transforms'][0]['target'])

    def test_identity_model_wrapper_requires_original_guid_and_identity(self):
        placement = self.add_source('r/1', 'Model')
        self.unity['sections']['transforms'][-1]['originalSource'] = dict(guid='a' * 32, fileId='-8679921383154817045')
        self.add_source(placement, 'Part')
        wrapper = self.add_slot(self.add_slot('r/0/1', 'Model'), 'Model')
        part = self.add_slot(wrapper, 'Part')
        self.assertEqual(part, self.compare()['transforms'][-1]['target'])
        self.converted['slots'][-2]['localPosition'] = [1, 0, 0]
        self.assertIsNone(self.compare()['transforms'][-1]['target'])

    def test_indexed_namesakes_verify_skin_only_and_detect_swaps(self):
        self.renderer['bones'] = [self.add_source('r/0', 'Twin') for _ in range(2)]
        targets = [self.add_slot('r/0/0', 'Twin') for _ in range(2)]
        for bone, target in zip(self.skin['bones'], targets):
            bone.update(target=target, serializedId='saved:' + target)
        result = self.compare()
        self.assertEqual('unverified', result['siblingOrders'][-1]['status'])
        binding = result['renderers'][0]['boneTargets']
        self.assertEqual('matched', binding['status'])
        self.assertEqual(targets, [b['target'] for b in binding['siblingIndexBindings']])
        self.skin['bones'].reverse()
        self.assertEqual(2, sum(d['kind'] == 'bone-target' for d in self.compare()['differences']))
        self.add_slot('r/0/0', 'Twin')
        self.assertEqual('unverified', self.compare()['renderers'][0]['boneTargets']['status'])

    def test_partial_order_retains_unknown_and_reports_reversed_subset(self):
        for name in ('A', 'B', 'C'):
            self.add_source('r/0', name)
        for name in ('C', 'A'):
            self.add_slot('r/0/0', name)
        result = self.compare()
        self.assertEqual('different', result['siblingOrders'][-1]['partialOrder'])
        self.assertEqual('sibling-order', result['unverified'][-1]['kind'])
        self.assertTrue(result['differences'][-1]['partial'])

    def test_live_merged_collider_requires_active_physics(self):
        body = self.add_source('r/0', 'Collider')
        self.add_slot('r/0/0', 'Collider')
        self.unity['editorOnlyTransforms'] = [body]
        sections = self.unity['sections']
        sections['transforms'][-1].update(activeSelf=False, activeInHierarchy=False,
                                          localPosition=dict(x=.1, y=0., z=0.))
        hips = self.add_source(self.add_source('r/1', 'Armature'), 'Hips')
        other = self.add_source(hips, 'Collider')
        def component(sid, kind, colliders):
            t = next(t for t in sections['transforms'] if t['id'] == sid)
            return dict(t, id=sid + '/c:' + kind + ':0', transform=sid, type=kind, enabled=True,
                        root=sid, colliders=colliders, parameters=[])
        sections['colliders'] = [component(sid, 'Collider', []) for sid in (body, other)]
        pb = component('r/1', 'PhysBone', [sections['colliders'][1]['id']])
        sections['physBones'] = [pb]
        result = self.compare()
        self.assertEqual(other, result['transforms'][3]['mergedCollider'])
        pb['enabled'] = False
        self.assertIn('editor-only-transform', [u['kind'] for u in self.compare()['unverified']])

    def test_asset_folder_requires_component_evidence_and_keeps_unknown_children(self):
        assets = self.add_slot('r', 'Assets')
        self.converted['slots'][-1]['serializedId'] = 'asset-folder'
        mesh = self.add_slot(assets, 'Mesh')
        self.assertNotIn(assets, self.compare()['generatedSlots'])
        self.converted['slots'][-1]['components'] = [
            dict(id=mesh + ':0', type='[FrooxEngine]FrooxEngine.StaticMesh', bones=None,
                 rigBones=None, slotReferences=[], enabled=True)]
        self.assertEqual([assets, mesh], self.compare()['generatedSlots'])
        unknown = self.add_slot(assets, 'Other')
        report = self.compare()
        self.assertEqual([mesh], report['generatedSlots'])
        self.assertIn(unknown, [s['id'] for s in report['unmappedSlots']])

    def test_rig_root_disambiguates_names_below_other_mapped_branches(self):
        self.add_slot('r/0/0', 'Coat')
        result = self.compare()
        self.assertEqual(['r', 'r/0/0', 'r/0/1'], [r['target'] for r in result['transforms']])
        self.assertEqual([], result['unverified'])
        self.assertEqual('no-differences', result['status'])
        self.add_slot('r/0', 'Coat')
        self.assertEqual('ambiguous', self.compare()['transforms'][2]['status'])
        self.rig.clear()
        self.assertIsNone(self.compare()['transforms'][0]['target'])

    def test_helper_requires_both_rig_and_driver(self):
        root = self.converted['slots'][0]
        for role, label, component, field in (
            ('LeftEye', 'Left Eye Pivot', 'CommonAvatar.EyeRotationDriver', 'Eyes[0].Root'),
            ('RightHand', 'Aligned Hand', 'FinalIK.VRIK', 'Solver.BoneReferences.rightHand'),
        ):
            with self.subTest(role=role):
                source = self.add_source('r/0', role)
                pivot = self.add_slot('r/0/0', label)
                target = self.add_slot(pivot, role)
                root['components'].append(dict(id='r:' + str(len(root['components'])),
                    type='[FrooxEngine]FrooxEngine.' + component, bones=None, rigBones=None,
                    slotReferences=[dict(field=field, target=pivot)]))
                def mapped():
                    return next(r['target'] for r in self.compare()['transforms'] if r['sourceId'] == source)
                self.assertIsNone(mapped())
                self.rig[role] = dict(target=target, serializedId='saved:' + target, status='resolved')
                self.assertEqual(target, mapped())
                root['components'][-1]['slotReferences'].clear()
                self.assertIsNone(mapped())

    def test_merged_expected_target_does_not_follow_a_miswired_skin(self):
        armature = self.add_source('r/1', 'Armature')
        hips = self.add_source(armature, 'Hips')
        self.renderer['bones'][0] = hips
        result = self.compare()
        self.assertEqual({'matched': 1}, result['summary']['mergedBoneTargets'])
        self.assertEqual({hips: 'r/0/0'}, result['mergedSources'])
        self.assertIsNone(result['transforms'][-1]['target'])
        self.skin['bones'].reverse()
        result = self.compare()
        self.assertEqual({'different': 1}, result['summary']['mergedBoneTargets'])
        self.assertEqual({}, result['mergedSources'])
        self.assertEqual('needs-review', result['status'])
        self.assertEqual('bone-target', result['differences'][0]['kind'])
        self.add_source(armature, 'Hips')
        self.assertEqual({}, self.compare()['summary']['mergedBoneTargets'])

    def test_traced_skin_target_takes_precedence_over_inferred_hips(self):
        hips = self.add_source(self.add_source('r/1', 'Armature'), 'Hips')
        self.add_source('r', 'AlternateHips')
        target = self.add_slot('r/0', 'AlternateHips')
        self.renderer['bones'][0] = hips
        entry = dict(index=1, action='merged', sourceGuid='a'*32, sourcePath=['Coat', 'Armature', 'Hips'],
                     destinationPath=['AlternateHips'], target=target, targetPath=['CenteredRoot', 'AlternateHips'])
        trace = dict(format='resopon.modular-avatar-merges', schemaVersion=1,
                     packageSha256=self.converted['packageSha256'], entries=[entry], warnings=[])
        wrong = self.traced(trace)
        self.assertEqual(target, wrong['mergeTrace'][hips]['target'])
        self.assertIn('bone-target', [d['kind'] for d in wrong['differences']])
        self.skin['bones'][0].update(target=target, serializedId='saved:' + target)
        correct = self.traced(trace)
        self.assertEqual('matched', correct['renderers'][0]['boneTargets']['status'])
        self.assertNotIn(hips, correct['mergedSources'])

    def test_other_armature_names_require_matching_renderer_root(self):
        armature = self.add_source('r/1', 'metarig')
        hips = self.add_source(armature, 'Hips')
        self.renderer['bones'][0] = hips
        self.assertEqual({}, self.compare()['summary']['mergedBoneTargets'])
        self.renderer['rootBone'] = hips
        self.assertEqual({'matched': 1}, self.compare()['summary']['mergedBoneTargets'])

    def test_merged_bone_rejects_duplicate_targets_and_unrelated_skins(self):
        armature = self.add_source('r/1', 'Armature')
        hips = self.add_source(armature, 'Hips')
        self.renderer['bones'][0] = self.add_source(hips, 'Skirt')
        self.add_slot('r/0/0', 'Skirt')
        self.assertEqual({'different': 1}, self.compare()['summary']['mergedBoneTargets'])
        self.add_slot('r/0/0', 'Skirt')
        self.assertEqual({}, self.compare()['summary']['mergedBoneTargets'])
        self.renderer['bones'][0] = hips
        self.renderer.update(transform='r/0', id='r/0/c:UnityEngine.SkinnedMeshRenderer:0', path='Hips')
        for key in ('skinSizes', 'skinBindings'):
            self.unity[key][0]['rendererId'] = self.renderer['id']
        self.skin['id'] = 'r/0/0:0'
        self.converted['slots'][2]['components'] = [self.converted['slots'][3]['components'].pop()]
        report = self.compare()
        self.assertEqual({}, report['summary']['mergedBoneTargets'])
        self.assertEqual('unverified', report['renderers'][0]['boneTargets']['status'])

    def test_numbered_merge_requires_original_bone_name(self):
        armature = self.add_source('r/1', 'Armature')
        self.renderer['bones'][0] = self.add_source(armature, 'Hips.1')
        self.assertEqual({}, self.compare()['summary']['mergedBoneTargets'])
        for bindings in (self.unity['skinBindings'][0], self.skin['skinSize']['bindings']):
            bindings['names'][0] = 'Hips'
        self.assertEqual({'matched': 1}, self.compare()['summary']['mergedBoneTargets'])


class ComparisonTests(unittest.TestCase):
    def test_cli_hashes_the_parser_snapshot_used_for_comparison(self):
        unity, converted = fixtures()
        revised, _ = fixtures(('ChangedBone', 'Mesh'))
        scratch = ROOT / '.tmp_verify'
        scratch.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(dir=scratch) as directory:
            expected, actual, saved, report = (Path(directory) / name for name in
                                               ('unity.json', 'parser.json', 'converted.json', 'report.json'))
            for path, data in ((expected, unity), (actual, unity), (saved, converted)):
                path.write_text(json.dumps(data), encoding='utf-8-sig')
            original_digest = comparison.sha256(actual)
            compare_captures = comparison.compare_captures

            def recapture(*args, **kwargs):
                actual.write_text(json.dumps(revised), encoding='utf-8')
                return compare_captures(*args, **kwargs)

            with mock.patch.object(comparison, 'compare_captures', side_effect=recapture):
                self.assertEqual(1, comparison.main([str(expected), str(actual), str(saved), '--report', str(report)]))
            result = json.loads(report.read_bytes())
            self.assertEqual('matched', result['parserParity']['status'])
            self.assertEqual(original_digest, result['inputs']['parser']['sha256'])
            self.assertNotEqual(original_digest, comparison.sha256(actual))

    def test_builtin_sphere_requires_the_referenced_provider_and_radius(self):
        unity, converted, component = sphere_fixture()
        def check():
            return comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertIn('builtin-sphere', [item['kind'] for item in check()['unverified']])
        with mock.patch.dict(component, sphereRadius=.5):
            self.assertEqual('matched-covered-fields', check()['status'])
            row, = comparison.compare(unity, unity, converted)['renderers']
            self.assertEqual('unverified', row['sphere']['status'])
        with mock.patch.dict(component, sphereRadius=None):
            self.assertEqual('builtin-sphere', check()['differences'][0]['kind'])

    def test_sphere_center_and_dimensions_include_wrappers_and_parent_units(self):
        unity, converted, component = sphere_fixture()
        component['sphereRadius'] = .5
        root, bone, mesh = converted['slots']
        # Same avatar pose after a whole-package rotation/translation. The FBX
        # wrapper uses centimeters and the authored sphere has unequal axis scales.
        root.update(localPosition=[5, -2, 8], localRotation=[0, 1, 0, 0])
        wrapper = dict(bone, id='r/1', siblingIndex=1, serializedId='wrapper', path=['Avatar', 'FBX'],
                       localScale=[.01] * 3, localRotation=[0, 0, 1, 0])
        mesh.update(id='r/1/0', siblingIndex=0, parent='r/1', path=['Avatar', 'FBX', 'Mesh'],
                    localPosition=[-100, 200, 300], localScale=[200, 300, 400])
        converted['slots'].insert(2, wrapper)
        component['id'] = 'r/1/0:0'
        source = unity['sections']['transforms'][-1]
        source.update(localPosition=dict(x=1, y=-2, z=3), localScale=dict(x=2, y=3, z=4))
        def check():
            return comparison.compare(unity, unity, converted, {'r': 'r'})['renderers'][0]['sphere']
        self.assertEqual('matched', check()['status'])
        with mock.patch.dict(mesh, localScale=[2, 3, 4]):
            self.assertEqual('different', check()['status'])
            self.assertLess(check()['centerDistanceMeters'], .001)
            without_anchors = comparison.compare(unity, unity, converted)['renderers'][0]['sphere']
            self.assertEqual('different', without_anchors['status'])
            self.assertAlmostEqual(.01, without_anchors['savedRmsRadiusMeters'] / without_anchors['unityRmsRadiusMeters'])
        with mock.patch.dict(mesh, localPosition=[100, 200, 300]):
            self.assertEqual('different', check()['status'])
            self.assertAlmostEqual(2, check()['centerDistanceMeters'])

    def test_sphere_diagonal_radii_distinguish_tilted_ellipsoids(self):
        unity, converted, component = sphere_fixture()
        component['sphereRadius'] = .5
        source = unity['sections']['transforms'][-1]
        mesh = converted['slots'][-1]
        sine, cosine = math.sin(math.pi / 8), math.cos(math.pi / 8)
        source.update(localScale=dict(x=2, y=1, z=1), localRotation=dict(x=0, y=0, z=sine, w=cosine))
        mesh.update(localScale=[2, 1, 1], localRotation=[0, 0, -sine, cosine])
        sphere = comparison.compare(unity, unity, converted, {'r': 'r'})['renderers'][0]['sphere']
        self.assertEqual(sphere['unity']['radiiMeters'][:3], sphere['saved']['radiiMeters'][:3])
        self.assertEqual('different', sphere['status'])

    def test_merged_collider_at_origin_does_not_inherit_other_colliders_activation(self):
        unity, converted = fixtures()
        transforms = unity['sections']['transforms']
        def add(parent, name, also_saved):
            index = sum(t['parent'] == parent for t in transforms)
            sid = parent + '/' + str(index)
            path = next(t['path'] for t in transforms if t['id'] == parent)
            t = dict(copy.deepcopy(transforms[1]), id=sid, parent=parent, siblingIndex=index, name=name,
                     path=(path + '/' + name).lstrip('/'))
            transforms.append(t)
            if also_saved:
                owner = next(s for s in converted['slots'] if s['id'] == parent)
                converted['slots'].append(dict(copy.deepcopy(converted['slots'][1]), id=sid, parent=parent,
                    siblingIndex=index, path=owner['path'] + [name], serializedId='saved:' + sid, components=[]))
            return t
        body = add('r/0', 'Collider', True)
        other = add(add('r/1', 'Bone', False)['id'], 'Collider', False)
        for t in (body, other):
            unity['sections']['colliders'].append(dict(t, id=t['id']+'/c:Collider:0', transform=t['id'],
                root=t['id'], type='Collider', enabled=True, colliders=[], parameters=[]))
        body.update(activeSelf=False, activeInHierarchy=False)
        body['localPosition']['x'] = .05
        def check(overrides=None):
            return comparison.compare(unity, unity, converted, overrides)
        result = check()
        self.assertEqual('ambiguous', next(r for r in result['transforms'] if r['sourceId']==body['id'])['status'])
        self.assertEqual([], result['differences'])
        self.assertIn('activeSelf',[i['kind'] for i in check({body['id']: body['id']})['differences']])
        unity['editorOnlyTransforms'] = [body['id']]
        result = check()
        self.assertEqual([], result['differences'])
        issue, = [x for x in result['unverified'] if x['kind'] == 'editor-only-transform']
        self.assertEqual('competing collider at the parent origin', issue['reason'])
        self.assertEqual('editor-only-transform', check({body['id']: body['id']})['differences'][0]['kind'])
        other['localPosition']['x'] = .05
        self.assertEqual('editor-only-transform', check()['differences'][0]['kind'])

    def test_only_proven_export_exclusions_allow_a_missing_renderer(self):
        unity, converted = fixtures()
        converted['slots'][-1]['components'] = []
        renderer, = unity['sections']['renderers']
        def check():
            return comparison.compare(unity, unity, converted, {'r/1': 'r/1'})
        self.assertEqual('renderer-count', check()['differences'][0]['kind'])
        with mock.patch.dict(renderer, mesh={'guid': '', 'fileId': '0'}):
            self.assertEqual('excluded', check()['renderers'][0]['status'])
        with mock.patch.dict(unity, emptyMeshRenderers=[renderer['id']]):
            self.assertEqual('excluded', check()['renderers'][0]['status'])
        renderer['activeInHierarchy'] = False
        self.assertEqual('renderer-count', check()['differences'][0]['kind'])

    def test_retained_empty_renderer_requires_saved_geometry_evidence(self):
        for skinned in (False, True):
            if skinned:
                unity, converted = fixtures()
                component, = converted['slots'][-1]['components']
            else:
                unity, converted, component = sphere_fixture()
            renderer, = unity['sections']['renderers']
            for null_mesh in (False, True):
                renderer['mesh'] = {'guid': '', 'fileId': '0'} if null_mesh else {'guid': 'a' * 32, 'fileId': '43'}
                unity['emptyMeshRenderers'] = [] if null_mesh else [renderer['id']]
                for evidence, expected in (({}, 'unverified'), ({'sphereRadius': .5}, 'different'),
                                           ({'hasGeometry': True}, 'different'), ({'hasGeometry': False}, 'matched')):
                    with self.subTest(skinned=skinned, null_mesh=null_mesh, evidence=evidence), mock.patch.dict(component, evidence):
                        report = comparison.compare(unity, unity, converted, {'r': 'r'})
                        self.assertEqual(expected, report['renderers'][0]['geometryStatus'])
                        self.assertEqual(expected == 'matched', report['status'] == 'matched-covered-fields')
                        for items, status in [('differences', 'different'), ('unverified', 'unverified')]:
                            self.assertEqual(expected == status, any(i['kind'] == 'empty-renderer-geometry' for i in report[items]))

    def test_empty_skinned_renderer_without_bones_needs_no_palette(self):
        unity, converted = fixtures()
        renderer, = unity['sections']['renderers']
        renderer.update(mesh={'guid': '', 'fileId': '0'}, bones=[], rootBone='')
        unity['emptyMeshRenderers'] = []
        unity['skinBindings'] = [dict(rendererId=renderer['id'], reason='missing mesh')]
        component, = converted['slots'][-1]['components']
        component.update(hasGeometry=False, bones=[], slotReferences=[], skinSize=dict(reason='missing embedded StaticMesh'))

        def report():
            return comparison.compare(unity, unity, converted, {'r': 'r'})

        self.assertEqual('matched-covered-fields', report()['status'])
        self.assertEqual({'excluded': 1}, report()['summary']['boneTargets'])
        with mock.patch.dict(renderer, bones=['r/0']):
            self.assertEqual('unverified', report()['renderers'][0]['boneTargets']['status'])
        with mock.patch.dict(component, hasGeometry=None):
            self.assertEqual('unverified', report()['renderers'][0]['boneTargets']['status'])
        with mock.patch.dict(component['skinSize'], bindings=dict(names=['Bone'], used=[0])):
            self.assertEqual('different', report()['renderers'][0]['boneTargets']['status'])

    def test_populated_static_renderer_requires_saved_geometry(self):
        unity, converted, component = sphere_fixture()
        unity['sections']['renderers'][0]['mesh'] = {'guid': 'b' * 32, 'fileId': '4300000'}
        unity['emptyMeshRenderers'] = []
        for evidence, expected in ((True, 'matched'), (False, 'different'), (None, 'unverified')):
            with self.subTest(evidence=evidence), mock.patch.dict(component, hasGeometry=evidence):
                report = comparison.compare(unity, unity, converted, {'r': 'r'})
                self.assertEqual(expected, report['renderers'][0]['geometryStatus'])
                self.assertEqual(expected == 'matched', report['status'] == 'matched-covered-fields')
                self.assertEqual(expected == 'different', any(i['kind'] == 'renderer-geometry' for i in report['differences']))
        # The older Unity exporter did not distinguish populated and empty mesh assets.
        del unity['emptyMeshRenderers']
        component['hasGeometry'] = False
        report = comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertEqual('unverified', report['renderers'][0]['geometryStatus'])

    def test_editor_only_subtree_is_required_to_be_absent(self):
        unity, converted = fixtures()
        unity['editorOnlyTransforms'] = ['r/1']
        transforms = unity['sections']['transforms']
        transforms.append(dict(transforms[1], id='r/1/0', parent='r/1', path='Mesh/Child', name='Child'))
        transforms.append(dict(transforms[1], id='r/2', siblingIndex=2, path='Live', name='Live'))
        def check():
            return comparison.compare(unity, unity, converted, {'r': 'r'})
        result = check()
        self.assertEqual({'editor-only-transform', 'editor-only-renderer'}, {d['kind'] for d in result['differences']})
        self.assertEqual('unexpected', result['renderers'][0]['status'])
        converted['slots'][-1].update(activeSelf=False, activeInHierarchy=False)
        self.assertIn('editor-only-renderer', [d['kind'] for d in check()['differences']])
        converted['slots'][-1] = dict(converted['slots'][1], id='r/1', siblingIndex=1,
                                      serializedId='live', path=['Avatar', 'Live'])
        result = check()
        self.assertEqual('matched-covered-fields', result['status'])
        self.assertEqual('excluded', result['renderers'][0]['status'])
        self.assertEqual(['r/0', 'r/2'], result['siblingOrders'][0]['expected'])
        self.assertEqual(0, result['summary']['unmappedSources'])

    def test_editor_only_namesake_cannot_claim_an_explicitly_mapped_live_object(self):
        unity, converted = fixtures(('Mesh', 'Mesh'))
        unity['editorOnlyTransforms'] = ['r/0']
        converted['slots'].pop(1)
        converted['slots'][-1]['components'][0]['bones'][0].update(target=None, status='null', serializedId=None)
        converted['slots'][-1]['components'][0]['slotReferences'].pop(0)
        report = comparison.compare(unity, unity, converted, {'r': 'r', 'r/1': 'r/1'})
        self.assertFalse(any(d['kind'].startswith('editor-only') for d in report['differences'] + report['unverified']))

    def test_neutral_only_replaces_the_named_renderer_channel(self):
        unity, converted = fixtures()
        skin, = unity['sections']['renderers']
        component, = converted['slots'][-1]['components']
        skin['blendShapes'] = [dict(index=i, name=n, weight=0.) for i, n in enumerate(('Smile', 'Blink'))]
        component.update(blendShapeNames=['Smile', 'Blink'], blendShapeWeights=[1., .5])
        unity['initialPoseWeights'] = {skin['id']: {'Smile': 1.}}
        report = comparison.compare(unity, unity, converted)
        self.assertEqual(['Blink'], [d['shape'] for d in report['differences']])
        component['blendShapeWeights'][0] = .4
        self.assertEqual(2, len(comparison.compare(unity, unity, converted)['differences']))

    def test_animator_release_requires_parser_parity_and_defers_to_unity(self):
        unity, converted = fixtures()
        skin, = unity['sections']['renderers']
        skin['blendShapes'] = [dict(index=0, name='Smile', weight=100.)]
        component, = converted['slots'][-1]['components']
        component.update(blendShapeNames=['Smile'], blendShapeWeights=[0.])
        parsed = copy.deepcopy(unity)
        parsed['animatorInitialPose'] = {skin['id']: {'Smile': 0.}}
        def differences():
            return comparison.compare(unity, parsed, converted)['differences']
        self.assertEqual([], differences())
        component['blendShapeWeights'][0] = 1.
        self.assertEqual(0., differences()[0]['expected'])
        component['blendShapeWeights'][0] = 0.
        unity['initialPoseWeights'] = {skin['id']: {'Smile': .5}}
        self.assertEqual(.5, differences()[0]['expected'])
        del unity['initialPoseWeights']
        parsed['sections']['renderers'][0]['blendShapes'][0]['weight'] = 0.
        self.assertEqual(1., differences()[0]['expected'])

    def test_silence_may_share_a_vowel_only_while_undriven(self):
        unity, converted = fixtures()
        renderer = unity['sections']['renderers'][0]['id']
        bindings = [dict(phoneme=p, renderer=renderer, shape='Open') for p in (0, 10)]
        unity['lipSync'] = [dict(mode=3, bindings=bindings)]
        actual = [dict(phoneme='aa', renderer='r/1:0', index=0, shape='Open')]
        converted['visemeDrivers'] = [dict(component='r/1:1', enabled=True, analyzer='r/0:2', bindings=actual)]
        def result():
            return comparison.compare(unity, unity, converted)['visemes']['status']
        self.assertEqual('matched', result())
        actual.append(dict(actual[0], phoneme='Silence'))
        self.assertEqual('different', result())
        actual.pop()
        bindings[0]['shape'] = 'Closed'
        self.assertEqual('different', result())

    def test_partial_viseme_sampling_still_rejects_a_known_silence_to_vowel_drive(self):
        unity, converted = fixtures()
        renderer = unity['sections']['renderers'][0]['id']
        unity['lipSync'] = [dict(mode=4, bindings=[dict(phoneme=p, renderer=renderer, shape='Open') for p in (0, 10)])]
        vowel = dict(phoneme='aa', renderer='r/1:0', index=0, shape='Open')
        actual = [vowel, dict(vowel, phoneme='PP', shape='Unknown')]
        converted['visemeDrivers'] = [dict(component='r/1:1', enabled=True, analyzer='r/0:2', bindings=actual)]
        def check():
            return comparison.compare(unity, unity, converted)['visemes']
        self.assertEqual('unverified', check()['status'])
        actual.append(dict(vowel, shape='WrongShape'))
        self.assertEqual('different', check()['status'])
        actual.pop()
        actual.append(dict(vowel, phoneme='Silence'))
        self.assertEqual('different', check()['status'])
        self.assertTrue(check()['incompleteSampling'])

    def test_unique_imported_child_renderer_checks_activation_and_identity(self):
        unity, converted = fixtures()
        owner = converted['slots'][-1]
        child = dict(copy.deepcopy(owner), parent='r/1', id='r/1/0', siblingIndex=0,
                     serializedId='saved:child', path=owner['path'] + ['Mesh'])
        child['components'][0]['id'] = 'r/1/0:0'
        owner['components'] = []
        converted['slots'].append(child)
        def report():
            return comparison.compare(unity, unity, converted, {'r/1': 'r/1'})
        self.assertEqual('r/1/0:0', report()['renderers'][0]['targetComponent'])
        child.update(activeSelf=False, activeInHierarchy=False)
        self.assertEqual('renderer-count', report()['differences'][0]['kind'])

    def test_renderer_enabled_is_ignored_with_old_and_new_unity_captures(self):
        unity, converted = fixtures()
        converted['slots'][-1]['components'][0]['enabled'] = False
        self.assertEqual([], comparison.compare(unity, unity, converted)['differences'])
        unity['sections']['renderers'][0]['enabled'] = True
        self.assertEqual([], comparison.compare(unity, unity, converted)['differences'])

    def test_viseme_compares_the_field_owner_and_saved_mesh_channel(self):
        unity, converted = fixtures()
        renderer = unity['sections']['renderers'][0]['id']
        unity['lipSync'] = [dict(mode=3, bindings=[dict(phoneme=10, renderer=renderer, shape='Open')])]
        saved = dict(phoneme='aa', renderer='r/1:0', index=4, shape='Open')
        driver = dict(component='r/1:1', enabled=True, analyzer='r/0:2', bindings=[saved])
        converted['visemeDrivers'] = []
        def check():
            return comparison.compare(unity, unity, converted)['visemes']
        self.assertEqual('different', check()['status'])
        converted['visemeDrivers'].append(driver)
        self.assertEqual('matched', check()['status'])
        for field, wrong in [('renderer', 'r/0:0'), ('shape', 'Blink'), ('phoneme', 'PP')]:
            with self.subTest(field=field), mock.patch.dict(saved, {field: wrong}):
                self.assertEqual('different', check()['status'])
        with mock.patch.dict(driver, analyzer=None):
            self.assertEqual('different', check()['status'])
        del converted['visemeDrivers']
        self.assertEqual('unverified', check()['status'])

    def test_direct_visemes_retain_evidence_when_one_name_is_unavailable(self):
        unity, converted = fixtures()
        renderer = unity['sections']['renderers'][0]['id']
        names = ['-none-'] + [''] * 9 + ['Open']
        unity['lipSync'] = [dict(mode=3, renderer=renderer, declaredShapes=names,
                                 bindings=[dict(phoneme=10, renderer=renderer, shape='Open')],
                                 reason='Configured viseme renderer, mesh or shape unavailable')]
        converted['visemeDrivers'] = []
        def check():
            return comparison.compare(unity, unity, converted)['visemes']
        self.assertEqual('different', check()['status'])
        self.assertEqual(['aa'], [entry['phoneme'] for entry in check()['missing']])
        saved = [dict(phoneme='aa', renderer='r/1:0', index=0, shape='Open')]
        converted['visemeDrivers'] = [dict(component='r/1:1', enabled=True, analyzer='r/0:2', bindings=saved)]
        self.assertEqual('matched', check()['status'])  # legacy capture with just the unset sentinel
        names[1] = 'MissingShape'
        self.assertEqual('unverified', check()['status'])
        saved.append(dict(saved[0], phoneme='Silence'))
        self.assertEqual('different', check()['status'])  # Silence was explicitly unset
        saved.clear()
        self.assertEqual('different', check()['status'])

    def test_viseme_uses_mapped_renderer_identity_for_same_named_siblings(self):
        unity, converted = fixtures(('Face', 'Face'))
        face, = unity['sections']['renderers']
        face['blendShapes'] = [dict(index=0, name='Open', weight=0.)]
        twin = dict(face, id=face['id'].replace('r/1', 'r/0'), transform='r/0')
        unity['sections']['renderers'].append(twin)
        skin, = converted['slots'][2]['components']
        skin.update(blendShapeNames=['Open'], blendShapeWeights=[0.])
        converted['slots'][1]['components'].append(dict(copy.deepcopy(skin), id='r/0:0'))
        unity['lipSync'] = [dict(mode=3, renderer=face['id'],
                                 bindings=[dict(phoneme=10, renderer=face['id'], shape='Open')])]
        binding = dict(phoneme='aa', renderer='r/1:0', index=0, shape='Open')
        converted['visemeDrivers'] = [dict(component='r:0', enabled=True, analyzer='r:1', bindings=[binding])]
        def check(mapping=None):
            return comparison.compare(unity, unity, converted, mapping)['visemes']['status']
        self.assertEqual('unverified', check())
        mapping = {'r/0': 'r/0', 'r/1': 'r/1'}
        self.assertEqual('matched', check(mapping))
        binding['renderer'] = 'r/0:0'
        self.assertEqual('different', check(mapping))

    def test_parameter_only_fills_unsampled_slots_from_the_declared_mesh(self):
        unity, converted = fixtures()
        skin, = unity['sections']['renderers']
        names = ['shape' + str(i) for i in range(15)]
        skin['blendShapes'] = [dict(index=i, name=n, weight=0.) for i, n in enumerate(names)]
        descriptor = dict(mode=4, renderer=skin['id'], declaredShapes=names.copy(),
                          bindings=[], reason='No independent full-weight shape observed at full Voice')
        unity['lipSync'] = [descriptor]
        phonemes = 'Silence PP FF TH DD kk CH SS nn RR aa E ih oh ou'.split()
        saved = [dict(phoneme=p, renderer='r/1:0', index=i, shape=n)
                 for i, (p, n) in enumerate(zip(phonemes, names))]
        converted['visemeDrivers'] = [dict(component='r/1:1', enabled=True, analyzer='r/0:2', bindings=saved)]
        def check():
            return comparison.compare(unity, unity, converted)['visemes']
        self.assertEqual(('matched', 15), (check()['status'], check()['declaredFallbacks']))
        saved.pop()
        self.assertEqual('different', check()['status'])
        descriptor['bindings'] = [dict(phoneme=0, renderer=skin['id'], shape=names[0])]
        descriptor['declaredShapes'][0] = names[1]
        descriptor['declaredShapes'][-3:] = ['', '-none-', 'unknown']
        result = check()
        self.assertEqual(('unverified', 11, 12), (result['status'], result['declaredFallbacks'], result['matched']))
        descriptor['renderer'] = 'missing'
        self.assertEqual(0, check()['declaredFallbacks'])

    def test_root_without_rig_requires_reviewed_mapping_and_only_covered_fields_match(self):
        unity, converted = fixtures()
        self.assertEqual('no-differences', comparison.compare(unity, unity, converted)['status'])
        report = comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertEqual('matched-covered-fields', report['status'])
        self.assertIn('not compared', report['limitations'][1])

    def test_scale_detects_explosion_with_identical_bones(self):
        unity, converted = fixtures()
        parser = copy.deepcopy(unity)
        del parser['skinSizes']
        component = converted['slots'][-1]['components'][0]
        for size, status in (([20, 8, 3], 'expanded'), ([.001] * 3, 'shrunk'),
                             ([.1, .2, .3], 'no-scale-outlier')):
            component['skinSize']['sizeMeters'] = size
            report = comparison.compare(unity, parser, converted, {'r': 'r'})
            self.assertEqual('matched', report['parserParity']['status'])
            self.assertEqual({status: 1}, report['summary']['skinScale'])
            self.assertEqual([] if status == 'no-scale-outlier' else ['skin-scale'],
                             [diff['kind'] for diff in report['differences']])
        for missing in ('unity', 'converted', 'weighted bone'):
            u, c = fixtures()
            if missing == 'unity':
                del u['skinSizes']
            elif missing == 'converted':
                del c['slots'][-1]['components'][0]['skinSize']
            else:
                c['slots'][-1]['components'][0]['skinSize']['reason'] = 'missing weighted bone'
            report = comparison.compare(u, parser, c, {'r': 'r'})
            self.assertEqual({'unverified': 1}, report['summary']['skinScale'])
            self.assertEqual('no-differences', report['status'])

    def test_duplicate_source_names_are_not_matched(self):
        unity, converted = fixtures(('Twin', 'Twin'))
        report = comparison.compare(unity, unity, converted)
        self.assertEqual(['ambiguous', 'ambiguous'], [r['status'] for r in report['transforms'][1:]])

    def test_unexpected_saved_renderer_on_mapped_bone_needs_review(self):
        unity, converted = fixtures()
        converted['slots'][1]['components'].append(dict(id='r/0:0', type='[FrooxEngine]FrooxEngine.MeshRenderer',
            enabled=True, bones=None, rigBones=None, blendShapeWeights=None, slotReferences=[]))
        report = comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertEqual('needs-review', report['status'])
        issue, = report['differences']
        self.assertEqual(('renderer-count', 'r/0', 0, 1, ['r/0:0']),
                         (issue['kind'], issue['target'], issue['expected'], issue['actual'], issue['convertedComponents']))

    def test_two_source_renderers_cannot_claim_one_saved_component(self):
        unity, converted = fixtures()
        renderer = unity['sections']['renderers'][0]
        unity['sections']['renderers'].append(dict(renderer, id=renderer['id'][:-1] + '1'))
        report = comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertEqual('needs-review', report['status'])
        self.assertEqual(['unverified', 'unverified'], [r['status'] for r in report['renderers']])
        self.assertEqual(['renderer-count'], [issue['kind'] for issue in report['differences']])

    def test_duplicate_output_names_are_not_first_match(self):
        unity, converted = fixtures()
        extra = copy.deepcopy(converted['slots'][1])
        extra.update(id='r/2', siblingIndex=2, serializedId='extra')
        converted['slots'].append(extra)
        report = comparison.compare(unity, unity, converted)
        self.assertEqual('ambiguous', report['transforms'][1]['status'])
        self.assertEqual(['r/0', 'r/2'], report['transforms'][1]['candidates'])

    def test_generated_root_ids_work_after_rename(self):
        unity, converted = fixtures(('hair', 'Mesh'))
        bone = converted['slots'][1]
        folder = dict(bone, id='r/2', siblingIndex=2, serializedId='folder', path=['Avatar', 'Renamed'])
        child = dict(bone, id='r/2/0', parent='r/2', serializedId='child', path=folder['path'] + ['hair'])
        converted['slots'].extend((folder, child))
        converted['generatedRoots'] = ['r/2']
        report = comparison.compare(unity, unity, converted)
        self.assertEqual(['r/2', 'r/2/0'], report['generatedSlots'])
        self.assertEqual(2, report['summary']['generatedSlots'])
        self.assertEqual('r/0', report['transforms'][1]['target'])
        self.assertEqual('matched', report['renderers'][0]['boneTargets']['status'])
        converted['generatedRoots'] = []
        self.assertEqual('ambiguous', comparison.compare(unity, unity, converted)['transforms'][1]['status'])

        converted['generatedRoots'] = ['r']
        with self.assertRaisesRegex(ValueError, 'generated root'):
            comparison.compare(unity, unity, converted)

    def test_endpoint_identification_uses_the_two_bone_chain(self):
        unity, converted = fixtures(('Authored Endpoint', 'Mesh'))
        converted['generatedRoots'] = []
        bone = converted['slots'][1]
        tip = dict(bone, id='r/2', siblingIndex=2, serializedId='tip')
        chain = dict(id='r/3:0', type='[FrooxEngine]FrooxEngine.DynamicBoneChain', enabled=True,
                     bones=None, rigBones=None, blendShapeWeights=None,
                     slotReferences=[dict(field='Bones[0].BoneSlot', target='r'),
                                     dict(field='Bones[1].BoneSlot', target=tip['id'])])
        selector = dict(chain, id='r/3:1', type='[FrooxEngine]FrooxEngine.ValueField<string>', slotReferences=[])
        controller = dict(bone, id='r/3', siblingIndex=3, serializedId='controller',
                          path=['Avatar', 'Renamed'], components=[chain, selector])
        binding = dict(bone, id='r/3/0', parent='r/3', serializedId='binding',
                       path=controller['path'] + ['Damping'],
                       components=[dict(selector, id='r/3/0:0', type='[FrooxEngine]FrooxEngine.DynamicField<float>')])
        converted['slots'].extend((tip, controller, binding))
        self.assertEqual('r/0', comparison.compare(unity, unity, converted)['transforms'][1]['target'])
        chain['slotReferences'].pop()
        self.assertEqual('ambiguous', comparison.compare(unity, unity, converted)['transforms'][1]['status'])

    def test_only_identified_dv_subtree_is_excluded_from_bone_candidates(self):
        unity, converted = fixtures(('hair', 'Mesh'))
        slots = converted['slots']
        root, bone, mesh = slots
        converted['generatedRoots'] = ['r/2']
        dv = dict(bone, id='r/2', siblingIndex=2, serializedId='dv',
                  path=root['path'] + ['<color=#00ffff>DV</color>'])
        slots.append(dv)
        parent = dv
        for name in ('Avatar', 'dynamic_bone_template', 'hair'):
            child = dict(bone, id=parent['id'] + '/0', parent=parent['id'], serializedId=name,
                         path=parent['path'] + [name])
            slots.append(child)
            parent = child

        def hair():
            return comparison.compare(unity, unity, converted)['transforms'][1]

        with self.subTest('authored bone present'):
            self.assertEqual('r/0', hair()['target'])
        slots.remove(bone)
        skin, = mesh['components']
        skin['bones'][0].update(target=None, status='null', serializedId=None)
        skin['slotReferences'].pop(0)
        with self.subTest('authored bone missing'):
            self.assertEqual('unmapped', hair()['status'])
        del converted['generatedRoots']
        self.assertEqual('r/2/0/0/0', hair()['target'])

    def test_generated_avatar_settings_and_children_cannot_replace_authored_slots(self):
        unity, converted = fixtures(('Avatar Settings', 'Mesh'))
        slots = converted['slots']
        bone = slots[1]
        settings = dict(bone, id='r/2', siblingIndex=2, serializedId='settings')
        child = dict(bone, id='r/2/0', parent='r/2', serializedId='child', path=settings['path'] + ['Mesh'])
        slots.extend((settings, child))
        converted['avatarSettingsRoots'] = ['r/2']
        converted['generatedRoots'] = ['r/2']

        report = comparison.compare(unity, unity, converted)
        self.assertEqual(['r/0', 'r/1'], [row['target'] for row in report['transforms'][1:]])
        self.assertEqual('matched', report['renderers'][0]['boneTargets']['status'])

        bone['path'] = ['Avatar', 'Other']
        self.assertEqual('unmapped', comparison.compare(unity, unity, converted)['transforms'][1]['status'])
        del converted['generatedRoots']
        self.assertEqual('r/2', comparison.compare(unity, unity, converted)['transforms'][1]['target'])

    def test_generated_template_is_not_a_source_mesh_candidate(self):
        unity, converted = fixtures()
        slots = converted['slots']
        slots[2]['path'][-1] = 'OtherMesh'
        parent = slots[0]
        for sid, name in [('r/2', 'Avatar Settings'), ('r/2/0', 'Dynamic Bone Settings'), ('r/2/0/0', 'Mesh')]:
            slot = dict(slots[1], id=sid, parent=parent['id'], siblingIndex=int(sid.split('/')[-1]),
                        serializedId=sid, path=parent['path'] + [name], components=[])
            slots.append(slot)
            parent = slot
        chain = dict(id=slot['id'] + ':0', type='[FrooxEngine]FrooxEngine.DynamicBoneChain',
                     enabled=False, slotReferences=[], bones=None, rigBones=None, blendShapeWeights=None)
        slot['components'].append(chain)
        for name in ('Avatar Settings', '<color=#00ffff>Avatar Settings</color>', 'Props'):
            with self.subTest(name=name):
                for child in slots[3:]:
                    child['path'][1] = name
                converted['generatedRoots'] = ['r/2']
                report = comparison.compare(unity, unity, converted)
                self.assertEqual('unmapped', report['transforms'][2]['status'])
                self.assertEqual('unverified', report['renderers'][0]['status'])
                converted['generatedRoots'] = []
                self.assertEqual(slot['id'], comparison.compare(unity, unity, converted)['transforms'][2]['target'])

    def test_generated_controller_does_not_hide_authored_dynamic_bone(self):
        def component(sid, name):
            return dict(id=sid, type='[FrooxEngine]FrooxEngine.' + name, enabled=True, slotReferences=[],
                        bones=None, rigBones=None, blendShapeWeights=None)

        for name in ('Dynamic Bone', 'Renamed'):
            with self.subTest(name=name):
                unity, converted = fixtures((name, 'Mesh'))
                authored = converted['slots'][1]
                authored.update(components=[
                    component('r/0:0', 'DynamicBoneChain'), component('r/0:1', 'ValueField<string>')])
                legacy_selector = dict(authored, id='r/0/0', parent='r/0', siblingIndex=0, serializedId='legacy selector',
                                       path=authored['path'] + ['Template Name'],
                                       components=[component('r/0/0:0', 'ValueField<string>')])
                wrapper = dict(legacy_selector, id='r/0/1', siblingIndex=1, serializedId='wrapper',
                               path=authored['path'] + ['Bindings'], components=[])
                wrapped_field = dict(wrapper, id='r/0/1/0', parent=wrapper['id'], siblingIndex=0, serializedId='wrapped',
                                     path=wrapper['path'] + ['Mesh'], components=[component('r/0/1/0:0', 'DynamicField<float>')])
                chain = component('r/2:0', 'DynamicBoneChain')
                selector = component('r/2:1', 'ValueField<string>')
                controller = dict(authored, id='r/2', siblingIndex=2, serializedId='controller',
                                  components=[chain, selector])
                binding = dict(authored, id='r/2/0', parent='r/2', siblingIndex=0, serializedId='binding',
                               path=controller['path'] + ['Damping'], components=[component('r/2/0:0', 'DynamicField<float>')])
                converted['slots'].extend((legacy_selector, wrapper, wrapped_field, controller, binding))
                report = comparison.compare(unity, unity, converted)
                self.assertEqual(authored['id'], report['transforms'][1]['target'])
                self.assertEqual('ambiguous', report['transforms'][2]['status'])
                self.assertIn(wrapped_field['id'], report['transforms'][2]['candidates'])
                converted['slots'].remove(binding)
                self.assertEqual('ambiguous', comparison.compare(unity, unity, converted)['transforms'][1]['status'])

    def test_generated_collider_cannot_satisfy_a_missing_unity_transform(self):
        for name in ('DB Collider', 'Renamed'):
            with self.subTest(name=name):
                unity, converted = fixtures((name, 'Mesh'))
                slot = converted['slots'][1]
                sphere = dict(id='r/0:0', type='[FrooxEngine]FrooxEngine.DynamicBoneSphereCollider', enabled=True,
                              slotReferences=[], bones=None, rigBones=None, blendShapeWeights=None)
                slot['components'] = [sphere]
                report = comparison.compare(unity, unity, converted, {'r': 'r'})
                self.assertEqual('unmapped', report['transforms'][1]['status'])
                self.assertNotEqual('matched-covered-fields', report['status'])
                slot['components'] = []
                self.assertEqual('r/0', comparison.compare(unity, unity, converted)['transforms'][1]['target'])

    def test_unreferenced_endpoint_remains_a_source_bone_without_generated_roots(self):
        unity, converted = fixtures(('Authored Endpoint', 'Mesh'))
        report = comparison.compare(unity, unity, converted)
        self.assertEqual('r/0', report['transforms'][1]['target'])

    def test_bone_order_and_repeated_entries_preserved(self):
        unity, converted = fixtures()
        converted['slots'][-1]['components'][0]['bones'].reverse()
        report = comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertEqual(2, sum(d['kind'] == 'bone-target' for d in report['differences']))

    def test_recover_unused_gap_and_detect_old_in_range_target(self):
        unity, converted = fixtures()
        source = unity['skinBindings'][0]
        source.update(names=['Unused', 'Bone', 'Mesh'], used=[1, 2])
        component = converted['slots'][-1]['components'][0]
        component['skinSize']['bindings']['names'] = ['Bone', 'Mesh']
        result = comparison.compare(unity, unity, converted)
        binding = result['renderers'][0]['boneTargets']
        self.assertEqual('recovered', binding['status'])
        self.assertEqual(['r/1', None], [r['original'] for r in binding['recoveredBindings']])
        component['bones'][0] = component['bones'][1].copy()
        result = comparison.compare(unity, unity, converted)
        self.assertIn('bone-target', [d['kind'] for d in result['differences']])
        for names, used in ((['Unused', 'Mesh', 'Bone'], [1, 2]), (['Unused', 'Bone', 'Mesh'], [0, 2])):
            source.update(names=names, used=used)
            result = comparison.compare(unity, unity, converted)
            self.assertNotIn('recoveredBindings', result['renderers'][0]['boneTargets'])

    def test_unnamed_or_single_renamed_palette_requires_index_agreement(self):
        for names in (['', ''], ['First', 'Second 1']):
            unity, converted = fixtures()
            unity['skinBindings'][0]['names'] = names
            binding = comparison.compare(unity, unity, converted)['renderers'][0]['boneTargets']
            self.assertEqual('matched', binding['status'])
            self.assertIn(1, binding['pairedByIndex'])
            converted['slots'][-1]['components'][0]['bones'].reverse()
            binding = comparison.compare(unity, unity, converted)['renderers'][0]['boneTargets']
            self.assertNotEqual('matched', binding['status'])

    def test_empty_mesh_with_no_slot_is_excluded_only_with_source_evidence(self):
        unity, converted = fixtures()
        converted['slots'].pop()
        self.assertEqual('unverified', comparison.compare(unity, unity, converted)['renderers'][0]['status'])
        unity['emptyMeshRenderers'] = [unity['sections']['renderers'][0]['id']]
        self.assertEqual('excluded', comparison.compare(unity, unity, converted)['renderers'][0]['status'])

    def test_unweighted_renderer_requires_both_empty_palettes(self):
        unity, converted = fixtures()
        unity['sections']['renderers'][0]['bones'] = []
        unity['skinBindings'][0].update(names=[], used=[])
        unity['skinSizes'][0].update(sizeMeters=None, reason='missing vertex weights')
        component = converted['slots'][-1]['components'][0]
        component.update(bones=[], skinSize=dict(reason='no bone bindings', bindings=dict(names=[], used=[])))
        self.assertEqual({'not-applicable': 1}, comparison.compare(unity, unity, converted)['summary']['skinScale'])
        del unity['skinBindings']
        self.assertEqual({'unverified': 1}, comparison.compare(unity, unity, converted)['summary']['skinScale'])

    def test_weighted_targets_survive_reindex_and_unused_tail_removal(self):
        unity, converted = fixtures()
        renderer, = unity['sections']['renderers']
        renderer['bones'].append('r')
        unity['skinBindings'][0]['names'].append('Unused')
        component = converted['slots'][-1]['components'][0]
        component['bones'].reverse()
        component['skinSize']['bindings']['names'].reverse()
        report = comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertEqual('matched-covered-fields', report['status'])
        self.assertEqual(2, report['renderers'][0]['boneTargets']['sameIndexDifferences'])
        unity['skinBindings'][0]['used'].append(2)
        issue, = comparison.compare(unity, unity, converted, {'r': 'r'})['differences']
        self.assertEqual(('missing-weighted-bone', 2), (issue['kind'], issue['sourceIndex']))

    def test_positive_extra_target_and_ambiguous_bindings(self):
        unity, converted = fixtures()
        source = unity['skinBindings'][0]
        source['used'] = [0]
        report = comparison.compare(unity, unity, converted)
        self.assertEqual(['extra-weighted-bone'], [d['kind'] for d in report['differences']])
        source.update(names=['Twin', 'Twin'], used=[0, 1])
        converted['slots'][-1]['components'][0]['bones'].reverse()
        report = comparison.compare(unity, unity, converted)
        self.assertEqual([], report['differences'])
        self.assertEqual('unverified', report['renderers'][0]['boneTargets']['status'])
        self.assertEqual('matched', report['renderers'][0]['boneTargets']['targetSet'])
        del unity['skinBindings']
        report = comparison.compare(unity, unity, converted)
        self.assertTrue(report['unverified'][-1]['entries'][0]['missingUnity'])

    def test_null_reference_only_fails_when_weighted(self):
        unity, converted = fixtures()
        saved = converted['slots'][-1]['components'][0]
        saved['bones'][1] = dict(target=None, status='null', serializedId=None)
        for palette in (unity['skinBindings'][0], saved['skinSize']['bindings']):
            palette['used'] = [0]
        report = comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertEqual('matched-covered-fields', report['status'])
        self.assertFalse(report['unresolvedOrNullBones'][0]['weighted'])
        saved['skinSize']['bindings']['used'].append(1)
        issue, = comparison.compare(unity, unity, converted)['differences']
        self.assertEqual(('bone-target', 1), (issue['kind'], issue['savedIndex']))

    def test_sibling_order_is_separate_from_skin_indices(self):
        unity, converted = fixtures()
        remap_slots(converted, {'r/0': 'r/1', 'r/1': 'r/0'})
        report = comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertEqual(['sibling-order'], [d['kind'] for d in report['differences']])
        self.assertEqual(['r/1', 'r/0'], report['siblingOrders'][0]['actual'])

    def test_helper_branch_order_and_missing_child(self):
        unity, converted = fixtures()
        helper = copy.deepcopy(converted['slots'][1])
        helper.update(serializedId='helper', path=['Avatar', 'Pivot'])
        bone = converted['slots'][1]
        bone.update(id='r/0/0', parent='r/0', path=['Avatar', 'Pivot', 'Bone'], siblingIndex=0)
        converted['slots'].insert(1, helper)
        skin = converted['slots'][-1]['components'][0]
        skin['bones'][0]['target'] = 'r/0/0'
        skin['slotReferences'][0]['target'] = 'r/0/0'
        mapping = {'r': 'r', 'r/0': 'r/0/0'}
        report = comparison.compare(unity, unity, converted, mapping)
        self.assertEqual('matched', report['siblingOrders'][0]['status'])
        remap_slots(converted, {'r/0': 'r/2', 'r/0/0': 'r/2/0'})
        mapping['r/0'] = 'r/2/0'
        report = comparison.compare(unity, unity, converted, mapping)
        self.assertEqual('different', report['siblingOrders'][0]['status'])
        next(s for s in converted['slots'] if s['path'][-1] == 'Mesh')['path'][-1] = 'Unknown'
        report = comparison.compare(unity, unity, converted, mapping)
        self.assertEqual('unverified', report['siblingOrders'][0]['status'])

    def test_null_and_unresolved_bones_are_distinct(self):
        unity, converted = fixtures()
        bones = converted['slots'][-1]['components'][0]['bones']
        bones[:] = [dict(target=None, status='null', serializedId=None),
                    dict(target=None, status='unresolved', serializedId='missing')]
        report = comparison.compare(unity, unity, converted)
        self.assertEqual(['null', 'unresolved'], [r['status'] for r in report['unresolvedOrNullBones']])

    def test_parser_differences_not_hidden_by_conversion(self):
        unity, converted = fixtures()
        parser = copy.deepcopy(unity)
        parser['sections']['transforms'][1]['localPosition']['x'] = 1.
        report = comparison.compare(unity, parser, converted, {'r': 'r'})
        self.assertEqual('different', report['parserParity']['status'])
        self.assertEqual('no-differences', report['status'])

    def test_numeric_transform_changes_are_observations_not_cross_space_assertions(self):
        unity, converted = fixtures()
        converted['slots'][1]['localPosition'] = [10, 0, 0]
        report = comparison.compare(unity, unity, converted, {'r': 'r'})
        self.assertEqual([], report['differences'])
        self.assertEqual([10, 0, 0], report['transforms'][1]['converted']['localPosition'])

    def test_malformed_hierarchy_and_references_rejected(self):
        for kind in ('parent', 'nan', 'target', 'serialized'):
            unity, converted = fixtures()
            if kind == 'parent':
                converted['slots'][1]['parent'] = 'r/1'
            elif kind == 'nan':
                converted['slots'][1]['localScale'][0] = float('nan')
            elif kind == 'target':
                converted['slots'][-1]['components'][0]['bones'][0]['target'] = 'r/99'
            else:
                converted['slots'][1]['serializedId'] = converted['slots'][0]['serializedId']
            with self.subTest(kind=kind), self.assertRaises(ValueError):
                comparison.compare(unity, unity, converted)

    def test_subtrees_do_not_double_count_across_mapped_nodes(self):
        unity, converted = fixtures()
        converted['slots'].append(dict(id='r/0/0', parent='r/0', siblingIndex=0, path=['Avatar', 'Bone', 'Helper'],
                                       serializedId='extra', tag='', activeSelf=True, activeInHierarchy=True,
                                       localPosition=[0, 0, 0], localRotation=[0, 0, 0, 1], localScale=[1, 1, 1], components=[]))
        report = comparison.compare(unity, unity, converted)
        self.assertEqual(2, sum(r['unmappedSlotCount'] for r in report['unmappedSubtrees']))

    def test_mapping_conflicts_do_not_silently_reuse_slot(self):
        unity, converted = fixtures()
        report = comparison.compare(unity, unity, converted, {'r': 'r/0'})
        self.assertEqual(['ambiguous', 'ambiguous'], [r['status'] for r in report['transforms'][:2]])

    def test_cli_preserves_reports_and_rejects_stale_mapping(self):
        unity, converted = fixtures()
        with tempfile.TemporaryDirectory() as directory:
            work = Path(directory)
            for name, data in [('unity', unity), ('parser', unity), ('converted', converted)]:
                (work / (name + '.json')).write_text(json.dumps(data), encoding='utf-8')
            arguments = [str(work / (name + '.json')) for name in ('unity', 'parser', 'converted')]
            arguments += ['--report', str(work / 'report.json')]
            self.assertEqual(1, comparison.main(arguments))
            original = (work / 'report.json').read_bytes()
            self.assertEqual(2, comparison.main(arguments))
            self.assertEqual(original, (work / 'report.json').read_bytes())
            (work / 'mapping.json').write_text(json.dumps(dict(unitySha256='0' * 64,
                packageSha256=converted['packageSha256'], transforms={'r': 'r'})), encoding='utf-8')
            self.assertEqual(2, comparison.main(arguments + ['--mapping', str(work / 'mapping.json')]))


class RunnerTests(unittest.TestCase):
    def run_case(self, scenario):
        unity, converted = fixtures()
        if scenario == 'review-unverified':
            unity['blink'] = {'status': 'captured', 'bindings': []}
        temporary_root = ROOT / '.tmp_verify'
        temporary_root.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(dir=temporary_root) as directory:
            work = Path(directory)
            source, expected, coverage = work / 'input.unitypackage', work / 'unity.json', work / 'coverage.json'
            source.write_bytes(b'synthetic package; engine is mocked')
            expected.write_text(json.dumps(unity), encoding='utf-8')
            case = dict(id='synthetic', status='captured', inputPath=str(source), expectedPath=str(expected),
                        inputSha256=comparison.sha256(source), expectedSha256=comparison.sha256(expected),
                        prefabGuid=unity['prefabGuid'], conversionArguments=[])
            coverage.write_text(json.dumps(dict(format='resopon.unity-resolved-coverage', schemaVersion=1,
                                                cases=[case])), encoding='utf-8')
            output = work / 'run'
            calls = []

            def execute(command, **kwargs):
                calls.append(command)
                if command[1] == 'build':
                    build = Path(command[-1])
                    build.mkdir(exist_ok=True)
                    for name in ('ResoPon', 'ResoPon.Core', 'ResoPon.Contracts', 'UnityReferenceDump', 'PackageRegressionDump'):
                        (build / (name + '.dll')).write_bytes(b'synthetic binary')
                elif Path(command[1]).name == 'UnityReferenceDump.dll':
                    if scenario == 'parser-failure':
                        return SimpleNamespace(returncode=1)
                    parser = dict(unity, blink={'status': 'unverified', 'bindings': []}) if scenario == 'review-unverified' else unity
                    Path(command[4]).write_text(json.dumps(parser), encoding='utf-8')
                elif Path(command[1]).name == 'ResoPon.dll' and command[2] != '--inspect':
                    target = Path(command[-1])
                    target.mkdir()
                    (target / 'avatar.resonitepackage').write_bytes(b'converted package')
                    if scenario == 'input-changed':
                        source.write_bytes(b'changed during conversion')
                elif Path(command[1]).name == 'PackageRegressionDump.dll':
                    converted['packageSha256'] = comparison.sha256(command[3])
                    Path(command[4]).write_text(json.dumps(converted), encoding='utf-8')
                return SimpleNamespace(returncode=0)

            with mock.patch.object(runner.subprocess, 'run', side_effect=execute), \
                    mock.patch.object(runner.subprocess, 'check_output', return_value='synthetic-head\n'):
                args = [str(coverage), '--case', 'synthetic', '--output', str(output)]
                if scenario in ('mapped', 'stale', 'review', 'review-unverified', 'tampered'):
                    mapping = work / 'mapping.json'
                    mapping.write_text(json.dumps(dict(unitySha256=comparison.sha256(expected),
                        packageSha256='0' * 64 if scenario == 'stale' else hashlib.sha256(b'converted package').hexdigest(),
                        transforms={'r': 'r'})), encoding='utf-8')
                    if scenario in ('review', 'review-unverified', 'tampered'):
                        self.assertEqual(1, runner.main(args))
                        if scenario == 'review-unverified':
                            parity = json.loads((output / 'parser-comparison.json').read_bytes())
                            self.assertFalse(parity['equal'])
                            self.assertEqual([], parity['differences'])
                            self.assertEqual('unverified', parity['blinkComparison']['status'])
                            self.assertEqual('unverified', json.loads((output / 'report.json').read_bytes())['stages']['parserParity'])
                        if scenario == 'tampered':
                            (output / 'converted.json').write_text('{}')
                        reviewed = work / 'reviewed'
                        args[-1] = str(reviewed)
                        args += ['--review-run', str(output)]
                        output = reviewed
                        calls.clear()
                    args += ['--mapping', str(mapping)]
                code = runner.main(args)
            return code, json.loads((output / 'report.json').read_text(encoding='utf-8')), calls

    def test_parser_failure_still_captures_but_never_passes(self):
        code, report, calls = self.run_case('parser-failure')
        self.assertEqual(1, code)
        self.assertEqual('failed', report['status'])
        self.assertEqual('failed', report['stages']['parserParity'])
        self.assertEqual('captured', report['stages']['capture'])
        self.assertEqual('no-differences', report['stages']['structureComparison'])
        self.assertEqual({'no-scale-outlier': 1}, report['summary']['skinScale'])
        self.assertTrue(any('--inspect' in command for command in calls))

    def test_reviewed_mapping_allows_match_and_stale_mapping_fails(self):
        code, report, _ = self.run_case('mapped')
        self.assertEqual((0, 'matched-covered-fields'), (code, report['status']))
        code, report, _ = self.run_case('stale')
        self.assertEqual((1, 'failed'), (code, report['status']))
        self.assertIn('stale mapping hashes', report['errors'])

    def test_review_saved_package_uses_original_capture_and_checks_its_hash(self):
        code, report, calls = self.run_case('review')
        self.assertEqual((0, 'matched-covered-fields', []), (code, report['status'], calls))
        self.assertIn('previousRun', report)
        code, report, calls = self.run_case('tampered')
        self.assertEqual((1, 'failed', []), (code, report['status'], calls))
        self.assertIn('Saved comparison input changed', report['errors'])

    def test_completed_unverified_parity_can_be_reviewed(self):
        code, report, calls = self.run_case('review-unverified')
        self.assertEqual((1, 'no-differences', []), (code, report['status'], calls))
        self.assertEqual('unverified', report['stages']['parserParity'])
        self.assertIn('previousRun', report)
        self.assertFalse(report['errors'])

    def test_input_changes_during_conversion_invalidate_successful_stages(self):
        code, report, _ = self.run_case('input-changed')
        self.assertEqual(1, code)
        self.assertEqual('failed', report['status'])
        self.assertEqual('captured', report['stages']['capture'])
        self.assertTrue(any('input changed' in e for e in report['errors']))


if __name__ == '__main__':
    unittest.main()
