using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using HuliacDev.Debugging;

namespace HuliacDev.Tests
{
    /// <summary>
    /// 런타임 인스펙터가 보일 멤버를 고르는 규칙(InspectorMembers) 검증.
    /// </summary>
    public class InspectorMembersTests
    {
        [Serializable]
        private class Nested
        {
            public int value;
        }

        private class NotSerializable
        {
        }

        private class Sample
        {
            public int publicField;
            [SerializeField] private float serializedField;
            private int privateField;
            [HideInInspector] public int hiddenField;
            [NonSerialized] public int nonSerializedField;
            public readonly int readonlyField = 1;
            public NotSerializable notSerializable;
            public Nested nested;
            public List<int> list;
            public int[,] multiArray;

            public int AutoProperty { get; set; }
            public int GetOnly => privateField;
            public string Name { get => _name; set => _name = value; }
            private string _name;

            [InspectorButton("Do It")]
            private void Button() { }

            [InspectorButton]
            private void WithParameter(int x) { }

            public float Serialized => serializedField;
        }

        private class BaseWithButton
        {
            [InspectorButton]
            private void ReplayIntro() { }
        }

        private class DerivedWithButton : BaseWithButton
        {
        }

        private class ProtectedProperty
        {
            [SerializeField] private float _speed;

            protected float Speed { get => _speed; set => _speed = value; }
        }

        private static HashSet<string> Names(Type type)
        {
            HashSet<string> names = new HashSet<string>();
            foreach (InspectorMember member in InspectorMembers.GetMembers(type)) names.Add(member.Name);
            return names;
        }

        /// <summary>public·[SerializeField] 필드와 getter가 public인 읽고 쓰는 속성만 보여야 함.</summary>
        [Test]
        public void 직렬화되는_필드와_읽고_쓰는_속성만_보인다()
        {
            HashSet<string> names = Names(typeof(Sample));

            CollectionAssert.IsSubsetOf(new[] { "publicField", "serializedField", "nested", "list", "AutoProperty", "Name" }, names);
            foreach (string hidden in new[] { "privateField", "hiddenField", "nonSerializedField", "readonlyField", "notSerializable", "multiArray", "GetOnly", "Serialized" })
            {
                Assert.IsFalse(names.Contains(hidden), hidden + "가 보이면 안 됨");
            }
        }

        /// <summary>자동 속성의 숨은 필드와 같은 이름 속성이 있는 "_name" 필드는 빼야 함.</summary>
        [Test]
        public void 속성의_숨은_필드는_뺀다()
        {
            HashSet<string> names = Names(typeof(Sample));

            Assert.IsFalse(names.Contains("_name"));
            foreach (string name in names) Assert.IsFalse(name.Contains("BackingField"), name);
        }

        /// <summary>같은 이름의 속성이 보이지 않으면(protected) [SerializeField] 필드를 보여야 함.</summary>
        [Test]
        public void 속성이_안_보이면_같은_이름의_필드를_보인다()
        {
            HashSet<string> names = Names(typeof(ProtectedProperty));

            Assert.IsTrue(names.Contains("_speed"));
            Assert.IsFalse(names.Contains("Speed"));
        }

        /// <summary>Transform은 Local Position·Local Euler Angles·Local Scale만 보여야 함.</summary>
        [Test]
        public void Transform은_위치_회전_크기만_보인다()
        {
            CollectionAssert.AreEquivalent(new[] { "localPosition", "localEulerAngles", "localScale" }, Names(typeof(Transform)));
        }

        /// <summary>읽기만 해도 머티리얼 사본을 만드는 Renderer.material은 숨겨야 함.</summary>
        [Test]
        public void Renderer의_material은_숨긴다()
        {
            HashSet<string> names = Names(typeof(MeshRenderer));
            Assert.IsFalse(names.Contains("material"));
            Assert.IsFalse(names.Contains("materials"));
            Assert.IsTrue(names.Contains("sharedMaterial"));
        }

        /// <summary>매개변수 없는 [InspectorButton] 메서드만 버튼이 되고, 라벨을 주면 그 라벨을 써야 함.</summary>
        [Test]
        public void 매개변수_없는_버튼_메서드만_모은다()
        {
            InspectorMethod[] methods = InspectorMembers.GetMethods(typeof(Sample));

            Assert.AreEqual(1, methods.Length);
            Assert.AreEqual("Do It", methods[0].Label);
        }

        /// <summary>기반 클래스의 private 버튼 메서드도 하위 클래스에서 보여야 하고, 라벨이 없으면 이름을 띄어 씀.</summary>
        [Test]
        public void 기반_클래스의_private_버튼도_모은다()
        {
            InspectorMethod[] methods = InspectorMembers.GetMethods(typeof(DerivedWithButton));

            Assert.AreEqual(1, methods.Length);
            Assert.AreEqual("Replay Intro", methods[0].Label);
        }

        /// <summary>값 읽고 쓰기가 필드와 속성 모두에서 되어야 함.</summary>
        [Test]
        public void 필드와_속성의_값을_읽고_쓴다()
        {
            Sample sample = new Sample();
            foreach (InspectorMember member in InspectorMembers.GetMembers(typeof(Sample)))
            {
                if (member.Name == "publicField") Assert.IsTrue(member.TrySetValue(sample, 5));
                if (member.Name == "Name") Assert.IsTrue(member.TrySetValue(sample, "abc"));
            }

            Assert.AreEqual(5, sample.publicField);
            Assert.AreEqual("abc", sample.Name);
        }

        /// <summary>이름을 띄어 쓰고 앞의 "m_"·"_"를 빼야 함.</summary>
        [TestCase("m_localPosition", "Local Position")]
        [TestCase("_speed", "Speed")]
        [TestCase("maxHP2", "Max HP 2")]
        [TestCase("ResetScore", "Reset Score")]
        public void 이름을_띄어_쓴다(string name, string expected)
        {
            Assert.AreEqual(expected, InspectorMembers.ToTitleCase(name));
        }
    }
}
