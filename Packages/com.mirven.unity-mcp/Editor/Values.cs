using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Mirven.UnityMcp
{
    /// <summary>Conversions between JSON values and Unity types, plus object and component lookup.</summary>
    public static class Values
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---- numbers and vectors ----

        static List<float> Floats(object v)
        {
            var l = new List<float>();
            if (v is List<object> items)
            {
                foreach (var x in items) l.Add(Convert.ToSingle(x, Inv));
            }
            else if (v is Dictionary<string, object> d)
            {
                foreach (var k in new[] { "x", "y", "z", "w" })
                    if (d.TryGetValue(k, out var n)) l.Add(Convert.ToSingle(n, Inv));
            }
            else if (v is string s)
            {
                foreach (var part in s.Trim('(', ')', '[', ']').Split(','))
                    l.Add(float.Parse(part.Trim(), NumberStyles.Float, Inv));
            }
            else if (v is double n) l.Add((float)n);
            else throw new ToolException("Expected a number array, got " + Json.Write(v) + ".");
            return l;
        }

        public static Vector2 ToVector2(object v)
        {
            var f = Floats(v);
            if (f.Count < 2) throw new ToolException("Expected [x, y].");
            return new Vector2(f[0], f[1]);
        }

        public static Vector3 ToVector3(object v)
        {
            var f = Floats(v);
            if (f.Count == 1) return Vector3.one * f[0];
            if (f.Count < 3) throw new ToolException("Expected [x, y, z].");
            return new Vector3(f[0], f[1], f[2]);
        }

        public static Vector4 ToVector4(object v)
        {
            var f = Floats(v);
            if (f.Count < 4) throw new ToolException("Expected [x, y, z, w].");
            return new Vector4(f[0], f[1], f[2], f[3]);
        }

        public static Color ToColor(object v)
        {
            if (v is string s)
            {
                if (ColorUtility.TryParseHtmlString(s, out var c)) return c;
                if (ColorUtility.TryParseHtmlString("#" + s, out c)) return c;
                throw new ToolException("Unknown color '" + s + "'. Use '#RRGGBB', '#RRGGBBAA', a name like 'red', or [r, g, b, a] in 0..1.");
            }
            var f = Floats(v);
            if (f.Count < 3) throw new ToolException("Expected a color like '#ff8800' or [r, g, b(, a)].");
            return new Color(f[0], f[1], f[2], f.Count > 3 ? f[3] : 1f);
        }

        public static string F(float f) => Math.Round(f, 3).ToString(Inv);
        public static string F(Vector2 v) => "(" + F(v.x) + ", " + F(v.y) + ")";
        public static string F(Vector3 v) => "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ")";
        public static string F(Vector4 v) => "(" + F(v.x) + ", " + F(v.y) + ", " + F(v.z) + ", " + F(v.w) + ")";
        public static string F(Color c) => "#" + ColorUtility.ToHtmlStringRGBA(c);

        // ---- objects ----

        public static IEnumerable<GameObject> Roots()
        {
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null)
            {
                yield return stage.prefabContentsRoot;
                yield break;
            }
            for (var i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                foreach (var go in scene.GetRootGameObjects()) yield return go;
            }
        }

        public static IEnumerable<GameObject> All()
        {
            foreach (var root in Roots())
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    yield return t.gameObject;
        }

        public static string PathOf(GameObject go)
        {
            var sb = new StringBuilder(go.name);
            for (var t = go.transform.parent; t != null; t = t.parent) sb.Insert(0, t.name + "/");
            return sb.ToString();
        }

#if UNITY_6000_4_OR_NEWER
        public static ulong IdOf(Object o) => EntityId.ToULong(o.GetEntityId());
        static bool TryResolveId(string target, out Object value)
        {
            value = null;
            if (!ulong.TryParse(target, NumberStyles.Integer, Inv, out var id)) return false;
            value = EditorUtility.EntityIdToObject(EntityId.FromULong(id));
            return true;
        }
#else
        public static int IdOf(Object o) => o.GetInstanceID();
        static bool TryResolveId(string target, out Object value)
        {
            value = null;
            if (!int.TryParse(target, NumberStyles.Integer, Inv, out var id)) return false;
            value = EditorUtility.InstanceIDToObject(id);
            return true;
        }
#endif

        /// <summary>Finds a GameObject by instance id, scene path ("Env/Ground") or unique name.</summary>
        public static GameObject Find(string target)
        {
            if (string.IsNullOrEmpty(target)) throw new ToolException("Missing 'target' (scene path like 'Env/Ground' or instance id).");
            if (TryResolveId(target, out var o))
            {
                if (o is GameObject g) return g;
                if (o is Component c) return c.gameObject;
                throw new ToolException("No GameObject with id " + target + ".");
            }

            var path = target.Trim('/');
            var parts = path.Split('/');
            foreach (var root in Roots())
            {
                if (root.name != parts[0]) continue;
                var t = root.transform;
                for (var i = 1; i < parts.Length && t != null; i++) t = Child(t, parts[i]);
                if (t != null) return t.gameObject;
            }

            if (parts.Length == 1)
            {
                var named = All().Where(g => g.name == path).ToList();
                if (named.Count == 1) return named[0];
                if (named.Count > 1)
                    throw new ToolException(named.Count + " objects are named '" + path + "': " +
                        string.Join(", ", named.Take(5).Select(PathOf)) + ". Use a full path or an instance id.");
            }
            throw new ToolException("No GameObject at '" + target + "'. Call hierarchy to see what exists.");
        }

        static Transform Child(Transform t, string name)
        {
            for (var i = 0; i < t.childCount; i++)
                if (t.GetChild(i).name == name) return t.GetChild(i);
            return null;
        }

        public static List<GameObject> FindMany(Args a, string key = "target")
        {
            var list = a.List(key);
            if (list.Count == 0) list.Add(a.Need(key));
            return list.Select(Find).ToList();
        }

        static Type[] componentTypes;

        /// <summary>Resolves "Rigidbody", "UnityEngine.Rigidbody" or "MyGame.Player" to a Component type.</summary>
        public static Type ComponentType(string name)
        {
            componentTypes = componentTypes ?? TypeCache.GetTypesDerivedFrom<Component>().Append(typeof(Transform)).Distinct().ToArray();
            var exact = componentTypes.Where(t => t.FullName == name).ToList();
            if (exact.Count > 0) return exact[0];
            var simple = componentTypes.Where(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (simple.Count == 1) return simple[0];
            if (simple.Count > 1)
            {
                var engine = simple.FirstOrDefault(t => t.Namespace == "UnityEngine");
                if (engine != null) return engine;
                throw new ToolException("'" + name + "' is ambiguous: " + string.Join(", ", simple.Select(t => t.FullName)) + ".");
            }
            throw new ToolException("No component type '" + name + "'. If it is your own script, call compile first.");
        }

        /// <summary>"Rigidbody" or "BoxCollider[1]" on a GameObject.</summary>
        public static Component FindComponent(GameObject go, string name)
        {
            var index = 0;
            var b = name.IndexOf('[');
            if (b > 0 && name.EndsWith("]"))
            {
                index = int.Parse(name.Substring(b + 1, name.Length - b - 2), Inv);
                name = name.Substring(0, b);
            }
            var type = ComponentType(name);
            var all = go.GetComponents(type);
            if (index >= all.Length)
                throw new ToolException("'" + go.name + "' has " + all.Length + " " + type.Name + " component(s).");
            return all[index];
        }

        public static string ComponentNames(GameObject go) =>
            string.Join(", ", go.GetComponents<Component>().Where(c => !(c is Transform)).Select(c => c == null ? "(missing script)" : c.GetType().Name));

        public static void MarkDirty(GameObject go)
        {
            if (go != null && go.scene.IsValid()) EditorSceneManager.MarkSceneDirty(go.scene);
        }

        // ---- serialized properties ----

        public static SerializedProperty Property(SerializedObject so, string name)
        {
            var p = so.FindProperty(name);
            if (p != null) return p;
            if (name.Length > 0)
            {
                p = so.FindProperty("m_" + char.ToUpperInvariant(name[0]) + name.Substring(1));
                if (p != null) return p;
            }
            var key = name.Replace(" ", "").ToLowerInvariant();
            var it = so.GetIterator();
            var names = new List<string>();
            for (var enter = true; it.NextVisible(enter); enter = false)
            {
                if (it.name.ToLowerInvariant() == key || it.displayName.Replace(" ", "").ToLowerInvariant() == key)
                    return so.FindProperty(it.propertyPath);
                if (it.name != "m_Script") names.Add(it.name);
            }
            throw new ToolException("No property '" + name + "' on " + so.targetObject.GetType().Name +
                ". Properties: " + string.Join(", ", names) + ".");
        }

        public static string Format(SerializedProperty p)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: return p.longValue.ToString(Inv);
                case SerializedPropertyType.Boolean: return p.boolValue ? "true" : "false";
                case SerializedPropertyType.Float: return Math.Round(p.doubleValue, 4).ToString(Inv);
                case SerializedPropertyType.String: return "\"" + p.stringValue + "\"";
                case SerializedPropertyType.Color: return F(p.colorValue);
                case SerializedPropertyType.ObjectReference: return Reference(p.objectReferenceValue);
                case SerializedPropertyType.LayerMask: return p.intValue.ToString(Inv);
                case SerializedPropertyType.Enum:
                    return p.enumValueIndex >= 0 && p.enumValueIndex < p.enumNames.Length ? p.enumNames[p.enumValueIndex] : p.intValue.ToString(Inv);
                case SerializedPropertyType.Vector2: return F(p.vector2Value);
                case SerializedPropertyType.Vector3: return F(p.vector3Value);
                case SerializedPropertyType.Vector4: return F(p.vector4Value);
                case SerializedPropertyType.Vector2Int: return p.vector2IntValue.ToString();
                case SerializedPropertyType.Vector3Int: return p.vector3IntValue.ToString();
                case SerializedPropertyType.Quaternion: return "euler " + F(p.quaternionValue.eulerAngles);
                case SerializedPropertyType.Rect: return p.rectValue.ToString();
                case SerializedPropertyType.Bounds: return "center " + F(p.boundsValue.center) + " size " + F(p.boundsValue.size);
                case SerializedPropertyType.ArraySize: return p.intValue.ToString(Inv);
                case SerializedPropertyType.Character: return "'" + (char)p.intValue + "'";
                case SerializedPropertyType.AnimationCurve: return "curve (" + p.animationCurveValue.length + " keys)";
                default:
                    if (p.isArray && p.propertyType == SerializedPropertyType.Generic) return "array[" + p.arraySize + "]";
                    return p.type;
            }
        }

        public static string Reference(Object o)
        {
            if (o == null) return "null";
            var path = AssetDatabase.GetAssetPath(o);
            if (!string.IsNullOrEmpty(path))
                return AssetDatabase.IsMainAsset(o) ? path : path + " (" + o.name + ")";
            if (o is Component c) return PathOf(c.gameObject) + " (" + c.GetType().Name + ")";
            if (o is GameObject g) return PathOf(g);
            return o.name + " (" + o.GetType().Name + ")";
        }

        public static void Set(SerializedProperty p, object v)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Integer: p.longValue = Convert.ToInt64(v, Inv); return;
                case SerializedPropertyType.Boolean: p.boolValue = v is bool b ? b : bool.Parse(v.ToString()); return;
                case SerializedPropertyType.Float: p.doubleValue = Convert.ToDouble(v, Inv); return;
                case SerializedPropertyType.String: p.stringValue = v?.ToString() ?? ""; return;
                case SerializedPropertyType.Color: p.colorValue = ToColor(v); return;
                case SerializedPropertyType.ObjectReference: p.objectReferenceValue = LoadReference(p, v); return;
                case SerializedPropertyType.LayerMask: p.intValue = LayerMaskOf(v); return;
                case SerializedPropertyType.Enum: SetEnum(p, v); return;
                case SerializedPropertyType.Vector2: p.vector2Value = ToVector2(v); return;
                case SerializedPropertyType.Vector3: p.vector3Value = ToVector3(v); return;
                case SerializedPropertyType.Vector4: p.vector4Value = ToVector4(v); return;
                case SerializedPropertyType.Vector2Int: { var f = ToVector2(v); p.vector2IntValue = new Vector2Int((int)f.x, (int)f.y); return; }
                case SerializedPropertyType.Vector3Int: { var f = ToVector3(v); p.vector3IntValue = new Vector3Int((int)f.x, (int)f.y, (int)f.z); return; }
                case SerializedPropertyType.Quaternion:
                {
                    var f = Floats(v);
                    p.quaternionValue = f.Count == 4 ? new Quaternion(f[0], f[1], f[2], f[3]) : Quaternion.Euler(ToVector3(v));
                    return;
                }
                case SerializedPropertyType.Rect: { var f = ToVector4(v); p.rectValue = new Rect(f.x, f.y, f.z, f.w); return; }
                case SerializedPropertyType.ArraySize: p.intValue = Convert.ToInt32(v, Inv); return;
                case SerializedPropertyType.Character: p.intValue = v.ToString()[0]; return;
            }

            if (p.isArray && v is List<object> items)
            {
                p.arraySize = items.Count;
                for (var i = 0; i < items.Count; i++) Set(p.GetArrayElementAtIndex(i), items[i]);
                return;
            }
            if (p.propertyType == SerializedPropertyType.Generic && v is Dictionary<string, object> fields)
            {
                foreach (var kv in fields)
                {
                    var child = p.FindPropertyRelative(kv.Key) ?? p.FindPropertyRelative("m_" + char.ToUpperInvariant(kv.Key[0]) + kv.Key.Substring(1));
                    if (child == null) throw new ToolException("'" + p.propertyPath + "' has no field '" + kv.Key + "'.");
                    Set(child, kv.Value);
                }
                return;
            }
            throw new ToolException("Can't set '" + p.propertyPath + "' (" + p.propertyType + ", " + p.type + ") from " + Json.Write(v) + ".");
        }

        static void SetEnum(SerializedProperty p, object v)
        {
            if (v is double n) { p.intValue = (int)n; return; }
            var s = v.ToString();
            var key = s.Replace(" ", "").ToLowerInvariant();
            for (var i = 0; i < p.enumNames.Length; i++)
            {
                if (p.enumNames[i].ToLowerInvariant() == key || p.enumDisplayNames[i].Replace(" ", "").ToLowerInvariant() == key)
                {
                    p.enumValueIndex = i;
                    return;
                }
            }
            throw new ToolException("'" + s + "' is not one of: " + string.Join(", ", p.enumNames) + ".");
        }

        static int LayerMaskOf(object v)
        {
            if (v is double n) return (int)n;
            var names = v is List<object> l ? l.Select(x => x.ToString()).ToArray() : v.ToString().Split(',').Select(x => x.Trim()).ToArray();
            return LayerMask.GetMask(names);
        }

        /// <summary>Asset path ("Assets/Mats/Red.mat"), sub-asset ("Assets/Art/Ship.fbx#Hull"), scene path, or null.</summary>
        static Object LoadReference(SerializedProperty p, object v)
        {
            if (v == null) return null;
            var s = v.ToString();
            if (s.Length == 0 || s == "null") return null;

            var want = p.type.StartsWith("PPtr<$") ? p.type.Substring(6, p.type.Length - 7) : null;
            bool Fits(Object o) => o != null && (want == null || o.GetType().Name == want || Inherits(o.GetType(), want));

            if (s.StartsWith("Assets/") || s.StartsWith("Packages/"))
            {
                var hash = s.IndexOf('#');
                var path = hash > 0 ? s.Substring(0, hash) : s;
                var sub = hash > 0 ? s.Substring(hash + 1) : null;
                var main = AssetDatabase.LoadMainAssetAtPath(path);
                if (main == null) throw new ToolException("No asset at '" + path + "'.");
                if (sub == null && Fits(main)) return main;
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (Fits(o) && (sub == null || o.name == sub)) return o;
                if (main is GameObject prefab && want != null)
                {
                    var t = ComponentTypeOrNull(want);
                    if (t != null && prefab.GetComponent(t) != null) return prefab.GetComponent(t);
                }
                throw new ToolException("'" + s + "' has nothing of type " + want + ".");
            }

            var go = Find(s);
            if (want == null || want == "GameObject" || want == "Object") return go;
            var type = ComponentTypeOrNull(want);
            var c = type != null ? go.GetComponent(type) : null;
            if (c == null) throw new ToolException("'" + s + "' has no " + want + ".");
            return c;
        }

        static Type ComponentTypeOrNull(string name)
        {
            try { return ComponentType(name); } catch (ToolException) { return null; }
        }

        static bool Inherits(Type t, string name)
        {
            for (; t != null; t = t.BaseType) if (t.Name == name) return true;
            return false;
        }
    }
}
