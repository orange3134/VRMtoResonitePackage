from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / 'scripts'))
import collider_evidence


class ColliderEvidenceTests(unittest.TestCase):
    def setUp(self):
        self.owner = 'owner'
        self.collider = dict(id='c', transform=self.owner, root='attach', enabled=True)
        self.bone = dict(id='pb', transform='holder', root='root', colliders=['c'],
                         enabled=True, activeInHierarchy=True)
        transforms = [dict(id=s, parent='', activeInHierarchy=True, localScale=dict(x=1, y=1, z=1))
                      for s in ('attach', 'root', 'owner')]
        self.unity = dict(sections=dict(transforms=transforms, colliders=[self.collider], physBones=[self.bone]))
        self.shape = dict(shapeType=0, insideBounds=False, radius=.1, height=.3,
                          position=[0, .2, 0], axis=[0, 1, 0])
        self.parser = dict(colliderShapes=dict(c=self.shape))
        self.placements = dict(attach='r/0', root='r/1')
        self.refs = []
        self.chain = dict(type='[FrooxEngine]FrooxEngine.DynamicBoneChain', id='r/1/0:0', enabled=True,
                          physics=dict(staticColliders=self.refs),
                          slotReferences=[dict(field='Bones[0].BoneSlot', target='r/1')])
        self.slots = {'r/0': dict(parent=None, localScale=[.01] * 3, components=[]),
                      'r/1/0': dict(parent='r/1', activeInHierarchy=True, components=[self.chain])}
        self.add_sphere(20)

    def add_sphere(self, y):
        slot = f'r/0/{len(self.refs)}'
        component = dict(type='[FrooxEngine]FrooxEngine.DynamicBoneSphereCollider', id=slot + ':0',
                         enabled=True, physics=dict(serializedId='sphere:' + slot, radius=10))
        self.slots[slot] = dict(parent='r/0', activeSelf=True, localPosition=[0, y, 0], components=[component])
        self.refs.append(component['physics']['serializedId'])

    def compare(self):
        self.differences, self.unverified = [], []
        return collider_evidence.compare(self.unity, self.parser, self.slots, self.placements,
                                         set(), {self.owner}, self.differences, self.unverified)

    def test_centimeter_sphere_shared_by_repeated_source_reference(self):
        self.bone['colliders'].append('c')
        result, = self.compare()[self.owner]
        self.assertEqual(result['attachment'], 'r/0')
        self.assertEqual(result['chains'][0]['spheres'], ['r/0/0:0'])
        self.assertEqual([], self.differences + self.unverified)

    def test_separate_attachments_merged_into_one_slot_keep_both_spheres(self):
        sections = self.unity['sections']
        sections['transforms'].append(dict(sections['transforms'][0], id='accessory'))
        sections['colliders'].append(dict(self.collider, id='other', root='accessory'))
        self.parser['colliderShapes']['other'] = self.shape
        self.placements['accessory'] = 'r/0'
        self.bone['colliders'].append('other')
        self.add_sphere(20)
        first, second = self.compare()[self.owner]
        self.assertEqual(['r/0/0:0'], first['chains'][0]['spheres'])
        self.assertEqual(['r/0/1:0'], second['chains'][0]['spheres'])
        self.refs.pop()
        self.assertEqual({}, self.compare())
        self.assertTrue(self.differences)

    def test_capsule_checks_actual_ordered_references(self):
        self.shape.update(shapeType=1, height=.25)
        self.add_sphere(20 - 25 / 6)
        self.add_sphere(20 + 25 / 6)
        self.assertIn(self.owner, self.compare())
        self.refs.reverse()
        self.assertEqual({}, self.compare())
        self.assertTrue(self.differences)

    def test_missing_or_wrong_static_reference(self):
        for refs in ([], ['unknown'], [None], ['sphere:r/0/0'] * 2):
            with self.subTest(refs=refs):
                self.refs[:] = refs
                self.assertEqual({}, self.compare())
                self.assertTrue(self.differences)

    def test_wrong_attachment_and_radius(self):
        slot = self.slots['r/0/0']
        slot.update(parent='r/1')
        self.assertEqual({}, self.compare())
        slot.update(parent='r/0')
        slot['components'][0]['physics']['radius'] = 30
        self.assertEqual({}, self.compare())

    def test_unsupported_omission_requires_exact_chain_remainder(self):
        self.shape['shapeType'] = 2
        self.collider['root'] = self.owner
        self.assertEqual({}, self.compare())
        self.refs.clear()
        self.assertEqual('unsupported-plane', self.compare()[self.owner][0]['projection'])
        self.shape.update(shapeType=1, insideBounds=True)
        self.assertEqual('unsupported-inside-bounds', self.compare()[self.owner][0]['projection'])
        self.unity['sections']['physBones'].clear()
        self.assertEqual('unreferenced', self.compare()[self.owner][0]['projection'])

    def test_missing_evidence_cannot_confirm_owner(self):
        self.chain['physics'].clear()
        self.assertEqual({}, self.compare())
        self.assertTrue(self.unverified)
        self.parser = None
        self.assertEqual({}, self.compare())
        self.assertTrue(self.unverified)

    def test_wrong_chain_or_activity_cannot_confirm_owner(self):
        self.chain['enabled'] = False
        self.assertEqual({}, self.compare())
        self.assertTrue(self.differences)
        self.chain['enabled'] = True
        self.chain['slotReferences'][0]['target'] = 'r/0'
        self.assertEqual({}, self.compare())
        self.assertTrue(self.unverified)

    def test_all_uses_must_match(self):
        self.unity['sections']['physBones'].append(dict(self.bone, id='other', root='attach'))
        self.assertEqual({}, self.compare())
        self.assertTrue(self.unverified)

    def test_one_saved_chain_cannot_confirm_two_source_chains(self):
        self.unity['sections']['physBones'].append(dict(self.bone, id='other'))
        self.assertEqual({}, self.compare())
        self.assertTrue(self.unverified)


if __name__ == '__main__':
    unittest.main()
