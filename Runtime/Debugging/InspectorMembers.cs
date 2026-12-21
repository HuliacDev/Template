using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HuliacDev.Debugging
{
    /// <summary>
    /// 인스펙터에 보이는 필드·속성 하나. 값을 읽고 쓰는 일을 맡으며, 속성 getter·setter가 던지는 예외는 잡아 실패로 돌려줌.
    /// </summary>
    internal sealed class InspectorMember
    {
        public readonly string Name;
        public readonly string DisplayName;
        public readonly string Tooltip;
        public readonly Type ValueType;
        private readonly FieldInfo _field;
        private readonly PropertyInfo _property;
        public readonly float RangeMin;
        public readonly float RangeMax;
        public readonly bool HasRange;

        public InspectorMember(MemberInfo member, Type valueType)
        {
            _field = member as FieldInfo;
            _property = member as PropertyInfo;
            Name = member.Name;
            DisplayName = InspectorMembers.ToTitleCase(member.Name);
            ValueType = valueType;

            TooltipAttribute tooltip = (TooltipAttribute)Attribute.GetCustomAttribute(member, typeof(TooltipAttribute), true);
            Tooltip = tooltip?.tooltip;

            RangeAttribute range = (RangeAttribute)Attribute.GetCustomAttribute(member, typeof(RangeAttribute), true);
            if (range != null)
            {
                HasRange = true;
                RangeMin = range.min;
                RangeMax = range.max;
            }
        }

        /// <summary>값을 읽음. 읽다가 예외가 나면 false.</summary>
        public bool TryGetValue(object target, out object value)
        {
            try
            {
                value = _field != null ? _field.GetValue(target) : _property.GetValue(target, null);
                return true;
            }
            catch (Exception)
            {
                value = null;
                return false;
            }
        }

        /// <summary>값을 씀. 쓰다가 예외가 나면(잘못된 태그, 읽기 전용 상태 등) false.</summary>
        public bool TrySetValue(object target, object value)
        {
            try
            {
                if (_field != null) _field.SetValue(target, value);
                else _property.SetValue(target, value, null);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>인스펙터에 버튼으로 보이는 메서드(<see cref="InspectorButtonAttribute"/>).</summary>
    internal sealed class InspectorMethod
    {
        public readonly string Label;
        private readonly MethodInfo _method;

        public InspectorMethod(MethodInfo method, string label)
        {
            _method = method;
            Label = string.IsNullOrEmpty(label) ? InspectorMembers.ToTitleCase(method.Name) : label;
        }

        /// <summary>메서드를 부름. 예외가 나면 그 예외를 돌려줌.</summary>
        public Exception Invoke(object target)
        {
            try
            {
                _method.Invoke(_method.IsStatic ? null : target, null);
                return null;
            }
            catch (TargetInvocationException e)
            {
                return e.InnerException ?? e;
            }
            catch (Exception e)
            {
                return e;
            }
        }
    }

    /// <summary>
    /// 형식마다 인스펙터에 보일 필드·속성·버튼 메서드를 찾아 캐시함.
    /// 필드는 public이거나 [SerializeField]인 것, 속성은 getter·setter가 모두 있고 getter가 public(또는 [SerializeField])인 것만 보임.
    /// 값 형식이 직렬화할 수 있는 것(기본 형식, enum, 자주 쓰는 Unity 구조체, UnityEngine.Object, 1차원 배열·List, [Serializable])이어야 하고,
    /// [Obsolete]·[NonSerialized]·[HideInInspector], 자동 속성의 숨은 필드와 같은 이름 속성의 필드는 뺌.
    /// 읽기만 해도 사본을 만드는 속성(Renderer.material 등)은 숨김 목록으로 막음. 런타임 리플렉션 금지 규칙의 예외인 디버그 도구 코드임.
    /// </summary>
    internal static class InspectorMembers
    {
        private const BindingFlags DeclaredInstance =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;

        private const string AllMembers = "*";

        private static readonly HashSet<Type> CommonTypes = new HashSet<Type>
        {
            typeof(string), typeof(Vector4), typeof(Vector3), typeof(Vector2), typeof(Vector3Int), typeof(Vector2Int),
            typeof(Rect), typeof(RectInt), typeof(Quaternion), typeof(Color), typeof(Color32), typeof(LayerMask),
            typeof(Bounds), typeof(BoundsInt), typeof(Matrix4x4), typeof(AnimationCurve), typeof(Gradient), typeof(RectOffset)
        };

        // 형식 이름별로 숨길 멤버. 그 형식이나 하위 형식을 볼 때 적용함. "*"는 모두 숨김.
        private static readonly MemberRule[] HiddenRules =
        {
            new MemberRule(typeof(Object), "hideFlags", "useGUILayout", "runInEditMode", "m_CachedPtr", "m_InstanceID", "m_UnityRuntimeErrorString"),
            new MemberRule(typeof(Renderer), "material", "materials"),
            new MemberRule(typeof(MeshFilter), "mesh"),
            new MemberRule(typeof(Transform), AllMembers),
            new MemberRule(typeof(Component), "name", "tag"),
            new MemberRule(typeof(Collider), "material"),
            new MemberRule(typeof(Collider2D), "material"),
            new MemberRule(typeof(CanvasRenderer), AllMembers),
            new MemberRule(typeof(Animator), "bodyPosition", "bodyRotation", "playbackTime"),
            new MemberRule(typeof(TMPro.TMP_Text), "fontMaterial", "fontMaterials"),
            // 읽기만 해도 머티리얼 사본을 만듦(대체 글꼴을 쓰는 글자의 자식 오브젝트).
            new MemberRule(typeof(TMPro.TMP_SubMeshUI), "material"),
            new MemberRule(typeof(TMPro.TMP_SubMesh), "material")
        };

        // 숨김 목록보다 앞서 보일 멤버.
        private static readonly MemberRule[] ExposedRules =
        {
            new MemberRule(typeof(Transform), "localPosition", "localEulerAngles", "localScale")
        };

        private static readonly Dictionary<Type, InspectorMember[]> MemberCache = new Dictionary<Type, InspectorMember[]>();
        private static readonly Dictionary<Type, InspectorMethod[]> MethodCache = new Dictionary<Type, InspectorMethod[]>();
        private static readonly List<InspectorMember> MemberBuffer = new List<InspectorMember>();
        private static readonly List<InspectorMethod> MethodBuffer = new List<InspectorMethod>();
        private static readonly List<Type> TypeChain = new List<Type>();
        private static readonly HashSet<string> PropertyNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<MethodInfo> MethodDefinitions = new HashSet<MethodInfo>();
        private static readonly StringBuilder TitleBuilder = new StringBuilder(64);

        /// <summary>형식의 보일 멤버(기반 형식 멤버 먼저). 없으면 빈 배열.</summary>
        public static InspectorMember[] GetMembers(Type type)
        {
            if (MemberCache.TryGetValue(type, out InspectorMember[] cached)) return cached;

            MemberBuffer.Clear();
            TypeChain.Clear();
            for (Type current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                TypeChain.Add(current);
            }

            for (int i = TypeChain.Count - 1; i >= 0; i--)
            {
                CollectDeclared(TypeChain[i], type);
            }

            InspectorMember[] result = MemberBuffer.ToArray();
            MemberCache[type] = result;
            return result;
        }

        /// <summary>형식의 버튼 메서드. 없으면 빈 배열.</summary>
        public static InspectorMethod[] GetMethods(Type type)
        {
            if (MethodCache.TryGetValue(type, out InspectorMethod[] cached)) return cached;

            MethodBuffer.Clear();
            MethodDefinitions.Clear();
            TypeChain.Clear();
            for (Type current = type; current != null && current != typeof(object); current = current.BaseType)
            {
                TypeChain.Add(current);
            }

            // 기반 형식의 private 메서드는 하위 형식의 GetMethods에 나오지 않으므로 형식마다 따로 모음(기반 형식 먼저).
            // override한 메서드는 처음 버튼이 된 정의 하나만 둠(가상 호출이라 가장 하위의 구현이 불림).
            for (int t = TypeChain.Count - 1; t >= 0; t--)
            {
                MethodInfo[] methods = TypeChain[t].GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                                                               BindingFlags.Static | BindingFlags.DeclaredOnly);
                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo method = methods[i];
                    if (method.GetParameters().Length != 0 || method.ContainsGenericParameters) continue;
                    if (MethodDefinitions.Contains(method.GetBaseDefinition())) continue;

                    InspectorButtonAttribute attribute = (InspectorButtonAttribute)Attribute.GetCustomAttribute(method, typeof(InspectorButtonAttribute), true);
                    if (attribute == null) continue;

                    MethodDefinitions.Add(method.GetBaseDefinition());
                    MethodBuffer.Add(new InspectorMethod(method, attribute.Label));
                }
            }

            InspectorMethod[] result = MethodBuffer.ToArray();
            MethodCache[type] = result;
            return result;
        }

        /// <summary>인스펙터가 다룰 수 있는(직렬화할 수 있는) 값 형식인지.</summary>
        public static bool IsSupported(Type type)
        {
            if (type.IsPrimitive || type.IsEnum || type == typeof(decimal) || CommonTypes.Contains(type)) return true;
            if (typeof(Object).IsAssignableFrom(type)) return true;
            if (type.IsArray) return type.GetArrayRank() == 1 && IsSupported(type.GetElementType());

            if (type.IsGenericType)
            {
                return type.GetGenericTypeDefinition() == typeof(List<>) && IsSupported(type.GetGenericArguments()[0]);
            }

            return Attribute.IsDefined(type, typeof(SerializableAttribute), false);
        }

        /// <summary>배열·List의 요소 형식. 둘 다 아니면 null.</summary>
        public static Type GetElementType(Type type)
        {
            if (type.IsArray) return type.GetElementType();
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>)) return type.GetGenericArguments()[0];
            return null;
        }

        /// <summary>"m_localPosition", "_speed", "maxHP2"를 "Local Position", "Speed", "Max HP 2"처럼 띄어 씀.</summary>
        public static string ToTitleCase(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;

            // 0: 소문자, 1: 밑줄(시작), 2: 숫자, 3: 대문자
            int lastCharType = 1;
            int index = text.Length > 1 && text[1] == '_' ? 2 : 0;
            TitleBuilder.Length = 0;
            for (; index < text.Length; index++)
            {
                char ch = text[index];
                if (char.IsUpper(ch))
                {
                    bool nextIsLower = text.Length > index + 1 && char.IsLower(text[index + 1]);
                    if ((lastCharType < 2 || nextIsLower) && TitleBuilder.Length > 0) TitleBuilder.Append(' ');
                    TitleBuilder.Append(ch);
                    lastCharType = 3;
                }
                else if (ch == '_')
                {
                    lastCharType = 1;
                }
                else if (char.IsDigit(ch))
                {
                    if (lastCharType != 2 && TitleBuilder.Length > 0) TitleBuilder.Append(' ');
                    TitleBuilder.Append(ch);
                    lastCharType = 2;
                }
                else
                {
                    if (lastCharType == 1 || lastCharType == 2)
                    {
                        if (TitleBuilder.Length > 0) TitleBuilder.Append(' ');
                        TitleBuilder.Append(char.ToUpperInvariant(ch));
                    }
                    else
                    {
                        TitleBuilder.Append(ch);
                    }

                    lastCharType = 0;
                }
            }

            return TitleBuilder.Length == 0 ? text : TitleBuilder.ToString();
        }

        /// <summary>한 형식에서 선언한 멤버 중 보일 것을 모음. inspected는 숨김·노출 규칙을 고르는 실제 형식.</summary>
        private static void CollectDeclared(Type declaring, Type inspected)
        {
            PropertyNames.Clear();
            PropertyInfo[] properties = declaring.GetProperties(DeclaredInstance);
            for (int i = 0; i < properties.Length; i++)
            {
                PropertyInfo property = properties[i];
                MethodInfo getter = property.GetGetMethod(true);
                if (getter == null || property.GetSetMethod(true) == null) continue;
                if (property.GetIndexParameters().Length > 0) continue;
                if (!IsSupported(property.PropertyType) || IsHiddenByAttribute(property)) continue;
                // override한 속성은 기반 형식에서 이미 모았음.
                if (getter.GetBaseDefinition().DeclaringType != getter.DeclaringType) continue;

                bool visible = getter.IsPublic || Attribute.IsDefined(property, typeof(SerializeField), true);
                if (!IsShown(inspected, property.Name, visible)) continue;

                // 보이는 속성과 이름이 같은 필드만 숨은 필드로 보고 뺌(속성이 안 보이면 필드를 보임).
                PropertyNames.Add(property.Name);
                MemberBuffer.Add(new InspectorMember(property, property.PropertyType));
            }

            FieldInfo[] fields = declaring.GetFields(DeclaredInstance);
            for (int i = 0; i < fields.Length; i++)
            {
                FieldInfo field = fields[i];
                if (field.IsLiteral || field.IsInitOnly) continue;
                if (!IsSupported(field.FieldType) || IsHiddenByAttribute(field)) continue;
                if (IsBackingField(field.Name)) continue;

                bool visible = field.IsPublic || Attribute.IsDefined(field, typeof(SerializeField), true);
                if (IsShown(inspected, field.Name, visible)) MemberBuffer.Add(new InspectorMember(field, field.FieldType));
            }
        }

        private static bool IsHiddenByAttribute(MemberInfo member)
        {
            return Attribute.IsDefined(member, typeof(ObsoleteAttribute), true) ||
                   Attribute.IsDefined(member, typeof(NonSerializedAttribute), true) ||
                   Attribute.IsDefined(member, typeof(HideInInspector), true);
        }

        /// <summary>자동 속성의 숨은 필드이거나, 앞의 "_"·"m_"를 뺀 이름이 같은 형식의 속성 이름과 같은 필드인지.</summary>
        private static bool IsBackingField(string name)
        {
            if (name.IndexOf("_BackingField", StringComparison.Ordinal) >= 0) return true;

            int start = name.Length > 2 && name[1] == '_' ? 2 : name.Length > 1 && name[0] == '_' ? 1 : 0;
            if (start == 0) return PropertyNames.Contains(name);

            foreach (string property in PropertyNames)
            {
                if (property.Length == name.Length - start &&
                    string.Compare(name, start, property, 0, property.Length, StringComparison.OrdinalIgnoreCase) == 0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>노출 목록에 있으면 보이고, 숨김 목록에 있으면 숨기고, 그 밖에는 visible을 따름.</summary>
        private static bool IsShown(Type inspected, string name, bool visible)
        {
            if (Matches(ExposedRules, inspected, name)) return true;
            if (Matches(HiddenRules, inspected, name)) return false;
            return visible;
        }

        private static bool Matches(MemberRule[] rules, Type inspected, string name)
        {
            for (int i = 0; i < rules.Length; i++)
            {
                MemberRule rule = rules[i];
                if (!rule.Type.IsAssignableFrom(inspected)) continue;

                for (int j = 0; j < rule.Names.Length; j++)
                {
                    string ruleName = rule.Names[j];
                    if (ruleName == AllMembers || ruleName == name) return true;
                }
            }

            return false;
        }

        private readonly struct MemberRule
        {
            public readonly Type Type;
            public readonly string[] Names;

            public MemberRule(Type type, params string[] names)
            {
                Type = type;
                Names = names;
            }
        }
    }
}
