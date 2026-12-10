using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mirven.UnityMcp
{
    static class ObjectTools
    {
        static readonly string[] Primitives = { "Cube", "Sphere", "Capsule", "Cylinder", "Plane", "Quad" };

        public static void Register(List<Tool> t)
        {
            t.Add(new Tool
            {
                Name = "inspect",
                Title = "Inspect object",
                Description = "A GameObject's transform and every component's serialized properties (property paths usable with set_property). " +
                              "Pass component to see just one.",
                ReadOnly = true,
                Input = new Schema()
                    .Str("target", "Scene path ('Env/Ground'), unique name or instance id.", true)
                    .Str("component", "Only this component, e.g. 'Rigidbody' or 'BoxCollider[1]'.")
                    .Int("max_props", "Max properties per component (default 40)."),
                Run = Inspect,
            });

            t.Add(new Tool
            {
                Name = "create_object",
                Title = "Create object",
                Description = "Create a primitive, an empty GameObject or a prefab instance, with transform, components and material in one call.",
                Input = new Schema()
                    .Str("name", "Object name.")
                    .Enum("primitive", "Primitive mesh to create.", Primitives)
                    .Str("prefab", "Prefab asset path to instantiate instead, e.g. 'Assets/Prefabs/Tree.prefab'.")
                    .Str("parent", "Parent scene path or id. Default: scene root.")
                    .Vec3("position", "Local position [x, y, z].")
                    .Vec3("rotation", "Local euler rotation in degrees.")
                    .Vec3("scale", "Local scale.")
                    .Strings("components", "Component types to add, e.g. ['Rigidbody', 'PlayerController'].")
                    .Str("material", "Material asset path for the renderer."),
                Run = Create,
            });

            t.Add(new Tool
            {
                Name = "modify_object",
                Title = "Modify object",
                Description = "Change name, parent, local transform, active state, tag, layer or static flag of one or more objects.",
                Input = new Schema()
                    .Strings("target", "Scene paths or ids.", true)
                    .Str("name", "New name.")
                    .Str("parent", "New parent path or id; '' or '/' moves to the scene root.")
                    .Vec3("position", "Local position.")
                    .Vec3("rotation", "Local euler rotation in degrees.")
                    .Vec3("scale", "Local scale.")
                    .Bool("active", "Active state.")
                    .Str("tag", "Tag.")
                    .Str("layer", "Layer name.")
                    .Bool("static", "Mark static (all static flags) or not.")
                    .Str("material", "Material asset path for the renderer."),
                Run = Modify,
            });

            t.Add(new Tool
            {
                Name = "delete_object",
                Title = "Delete objects",
                Description = "Delete GameObjects (with children). Undoable.",
                Destructive = true,
                Input = new Schema().Strings("target", "Scene paths or ids.", true),
                Run = a =>
                {
                    var gos = Values.FindMany(a);
                    var names = gos.Select(Values.PathOf).ToList();
                    Undo.SetCurrentGroupName("MCP: delete " + string.Join(", ", names));
                    foreach (var go in gos)
                    {
                        Values.MarkDirty(go);
                        Undo.DestroyObjectImmediate(go);
                    }
                    return "Deleted " + string.Join(", ", names) + ".";
                },
            });

            t.Add(new Tool
            {
                Name = "add_component",
                Title = "Add component",
                Description = "Add a component (built-in or your own script) and optionally set its properties.",
                Input = new Schema()
                    .Strings("target", "Scene paths or ids.", true)
                    .Str("type", "Component type, e.g. 'Rigidbody', 'AudioSource', 'MyGame.Health'.", true)
                    .Map("values", "Properties to set, e.g. {\"mass\": 2, \"useGravity\": false}."),
                Run = a =>
                {
                    var type = Values.ComponentType(a.Need("type"));
                    var gos = Values.FindMany(a);
                    Undo.SetCurrentGroupName("MCP: add " + type.Name);
                    var sb = new StringBuilder();
                    foreach (var go in gos)
                    {
                        var c = Undo.AddComponent(go, type);
                        if (c == null) throw new ToolException("Unity refused to add " + type.Name + " to '" + go.name + "' (duplicate or conflicting component?).");
                        var vals = a.Obj("values");
                        if (vals != null) SetValues(c, vals);
                        Values.MarkDirty(go);
                        sb.Append("Added ").Append(type.Name).Append(" to ").Append(Values.PathOf(go)).Append('\n');
                    }
                    return sb.ToString().TrimEnd();
                },
            });

            t.Add(new Tool
            {
                Name = "remove_component",
                Title = "Remove component",
                Description = "Remove a component from objects.",
                Destructive = true,
                Input = new Schema()
                    .Strings("target", "Scene paths or ids.", true)
                    .Str("type", "Component type, or 'Type[1]' for the second one.", true),
                Run = a =>
                {
                    var name = a.Need("type");
                    var gos = Values.FindMany(a);
                    Undo.SetCurrentGroupName("MCP: remove " + name);
                    foreach (var go in gos)
                    {
                        var c = Values.FindComponent(go, name);
                        if (c is Transform) throw new ToolException("Transform can't be removed.");
                        Values.MarkDirty(go);
                        Undo.DestroyObjectImmediate(c);
                    }
                    return "Removed " + name + " from " + string.Join(", ", gos.Select(Values.PathOf)) + ".";
                },
            });

            t.Add(new Tool
            {
                Name = "set_property",
                Title = "Set properties",
                Description = "Set serialized properties on a component (or a material / ScriptableObject asset). Names from inspect, " +
                              "or plain names like 'mass'. Object references take asset paths ('Assets/Mats/Red.mat') or scene paths.",
                Input = new Schema()
                    .Str("target", "Scene path / id, or an asset path for assets.", true)
                    .Str("component", "Component type on the GameObject (omit for assets).")
                    .Map("values", "Property → value, e.g. {\"m_Mass\": 3, \"drag\": 0.5, \"m_Materials\": [\"Assets/Red.mat\"]}.", true),
                Run = SetProperty,
            });
        }

        static object Inspect(Args a)
        {
            var go = Values.Find(a.Need("target"));
            var max = a.Int("max_props", 40);
            var sb = new StringBuilder();
            sb.Append(Values.PathOf(go)).Append("  #").Append(Values.IdOf(go))
              .Append(go.activeSelf ? "" : "  (inactive)")
              .Append("  tag ").Append(go.tag).Append("  layer ").Append(LayerMask.LayerToName(go.layer))
              .Append(go.isStatic ? "  static" : "").Append('\n');

            var only = a.Str("component");
            var comps = only != null ? new[] { Values.FindComponent(go, only) } : go.GetComponents<Component>();
            foreach (var c in comps)
            {
                if (c == null) { sb.Append("(missing script)\n"); continue; }
                if (c is Transform t)
                {
                    sb.Append(c.GetType().Name).Append(": local pos ").Append(Values.F(t.localPosition))
                      .Append(" rot ").Append(Values.F(t.localEulerAngles))
                      .Append(" scale ").Append(Values.F(t.localScale))
                      .Append(" | world pos ").Append(Values.F(t.position)).Append('\n');
                    if (!(c is RectTransform)) continue;
                }
                AppendComponent(sb, c, max);
            }
            return sb.ToString().TrimEnd();
        }

        public static void AppendComponent(StringBuilder sb, Object c, int max)
        {
            var enabled = c is Behaviour b && !b.enabled ? " (disabled)" : "";
            sb.Append(c.GetType().Name).Append(enabled).Append('\n');
            var so = new SerializedObject(c);
            var it = so.GetIterator();
            var count = 0;
            for (var enter = true; it.NextVisible(enter); )
            {
                enter = false;
                if (it.propertyPath == "m_Script") continue;
                if (count++ >= max) { sb.Append("  …\n"); break; }
                sb.Append("  ").Append(it.propertyPath).Append(" = ").Append(Values.Format(it));
                if (it.isArray && it.propertyType == SerializedPropertyType.Generic && it.arraySize > 0 && it.arraySize <= 8)
                {
                    var items = new List<string>();
                    for (var i = 0; i < it.arraySize; i++) items.Add(Values.Format(it.GetArrayElementAtIndex(i)));
                    sb.Append(" [").Append(string.Join(", ", items)).Append(']');
                }
                else if (it.propertyType == SerializedPropertyType.Generic && !it.isArray && it.hasVisibleChildren)
                {
                    var parts = new List<string>();
                    var child = it.Copy();
                    var end = it.GetEndProperty();
                    for (var go = child.NextVisible(true); go && !SerializedProperty.EqualContents(child, end) && parts.Count < 8; go = child.NextVisible(false))
                        parts.Add(child.name + ": " + Values.Format(child));
                    sb.Append(" {").Append(string.Join(", ", parts)).Append('}');
                }
                sb.Append('\n');
            }
        }

        static object Create(Args a)
        {
            GameObject go;
            var prim = a.Str("primitive");
            var prefabPath = a.Str("prefab");
            if (!string.IsNullOrEmpty(prefabPath))
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) throw new ToolException("No prefab at '" + prefabPath + "'.");
                go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            }
            else if (!string.IsNullOrEmpty(prim))
            {
                var match = Primitives.FirstOrDefault(p => string.Equals(p, prim, StringComparison.OrdinalIgnoreCase));
                if (match == null) throw new ToolException("primitive must be one of " + string.Join(", ", Primitives) + ".");
                go = GameObject.CreatePrimitive((PrimitiveType)Enum.Parse(typeof(PrimitiveType), match));
            }
            else go = new GameObject();

            Undo.RegisterCreatedObjectUndo(go, "MCP: create");
            try
            {
                go.name = a.Str("name") ?? (prim != null ? char.ToUpperInvariant(prim[0]) + prim.Substring(1) : go.name == "" ? "GameObject" : go.name);
                Undo.SetCurrentGroupName("MCP: create " + go.name);
                var parent = a.Str("parent");
                if (!string.IsNullOrEmpty(parent)) go.transform.SetParent(Values.Find(parent).transform, false);
                ApplyTransform(go.transform, a);
                foreach (var typeName in a.List("components"))
                {
                    var type = Values.ComponentType(typeName.Trim());
                    if (go.GetComponent(type) == null || !Attribute.IsDefined(type, typeof(DisallowMultipleComponent)))
                        if (go.AddComponent(type) == null) throw new ToolException("Unity refused to add " + type.Name + ".");
                }
                ApplyMaterial(go, a.Str("material"));
            }
            catch
            {
                Object.DestroyImmediate(go);
                throw;
            }
            Values.MarkDirty(go);
            return "Created " + Values.PathOf(go) + "  #" + Values.IdOf(go) +
                   (Values.ComponentNames(go).Length > 0 ? "  [" + Values.ComponentNames(go) + "]" : "");
        }

        static void ApplyTransform(Transform t, Args a)
        {
            var p = a.Vec3("position");
            var r = a.Vec3("rotation");
            var s = a.Vec3("scale");
            if (p.HasValue) t.localPosition = p.Value;
            if (r.HasValue) t.localEulerAngles = r.Value;
            if (s.HasValue) t.localScale = s.Value;
        }

        static void ApplyMaterial(GameObject go, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) throw new ToolException("No material at '" + path + "'. Create one with create_material.");
            var r = go.GetComponent<Renderer>();
            if (r == null) throw new ToolException("'" + go.name + "' has no Renderer for a material.");
            Undo.RecordObject(r, "MCP: material");
            r.sharedMaterial = mat;
        }

        static object Modify(Args a)
        {
            var gos = Values.FindMany(a);
            Undo.SetCurrentGroupName("MCP: modify " + string.Join(", ", gos.Select(g => g.name)));
            foreach (var go in gos)
            {
                Undo.RecordObject(go, "MCP: modify");
                Undo.RecordObject(go.transform, "MCP: modify");
                if (a.Has("name")) go.name = a.Str("name");
                if (a.Has("parent"))
                {
                    var p = a.Str("parent");
                    var parent = p == "" || p == "/" ? null : Values.Find(p).transform;
                    if (parent != null && parent.IsChildOf(go.transform)) throw new ToolException("Can't parent '" + go.name + "' under its own child.");
                    Undo.SetTransformParent(go.transform, parent, "MCP: parent");
                }
                ApplyTransform(go.transform, a);
                if (a.Has("active")) go.SetActive(a.Bool("active"));
                if (a.Has("tag")) go.tag = a.Str("tag");
                if (a.Has("layer"))
                {
                    var layer = LayerMask.NameToLayer(a.Str("layer"));
                    if (layer < 0) throw new ToolException("No layer '" + a.Str("layer") + "'.");
                    go.layer = layer;
                }
                if (a.Has("static")) GameObjectUtility.SetStaticEditorFlags(go, a.Bool("static") ? (StaticEditorFlags)~0 : 0);
                ApplyMaterial(go, a.Str("material"));
                Values.MarkDirty(go);
            }
            var t = gos[0].transform;
            return "Modified " + string.Join(", ", gos.Select(Values.PathOf)) +
                   (gos.Count == 1 ? ". Now local pos " + Values.F(t.localPosition) + " rot " + Values.F(t.localEulerAngles) + " scale " + Values.F(t.localScale) : "") + ".";
        }

        static object SetProperty(Args a)
        {
            var target = a.Need("target");
            var vals = a.Obj("values");
            if (vals == null || vals.Count == 0) throw new ToolException("Pass values as an object, e.g. {\"mass\": 2}.");

            Object obj;
            if (target.StartsWith("Assets/") || target.StartsWith("Packages/"))
            {
                obj = AssetDatabase.LoadMainAssetAtPath(target);
                if (obj == null) throw new ToolException("No asset at '" + target + "'.");
                if (obj is GameObject prefab && a.Has("component")) obj = Values.FindComponent(prefab, a.Str("component"));
            }
            else
            {
                var go = Values.Find(target);
                obj = a.Has("component") ? (Object)Values.FindComponent(go, a.Str("component")) : go;
            }

            var changed = SetValues(obj, vals);
            if (obj is Component c) Values.MarkDirty(c.gameObject);
            else if (obj is GameObject g) Values.MarkDirty(g);
            else EditorUtility.SetDirty(obj);
            return "Set on " + Values.Reference(obj) + " " + obj.GetType().Name + ": " + string.Join(", ", changed) + ".";
        }

        static List<string> SetValues(Object obj, Dictionary<string, object> vals)
        {
            var so = new SerializedObject(obj);
            var changed = new List<string>();
            foreach (var kv in vals)
            {
                var p = Values.Property(so, kv.Key);
                Values.Set(p, kv.Value);
                changed.Add(p.propertyPath + " = " + Values.Format(p));
            }
            so.ApplyModifiedProperties();
            Undo.SetCurrentGroupName("MCP: set " + string.Join(", ", vals.Keys));
            return changed;
        }
    }
}
