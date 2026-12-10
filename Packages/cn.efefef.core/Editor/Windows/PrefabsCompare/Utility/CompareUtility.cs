using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace EasyFramework.Edit.Windows.PrefabsCompare
{
    public class CompareUtility
    {
        /// <summary>
        /// ID计数器
        /// </summary>
        static int idCounter;

        /// <summary>
        /// 组件数组（重复利用）
        /// </summary>
        static readonly List<Component> _leftComponentList = new List<Component>();

        /// <summary>
        /// 组件数组（重复利用）
        /// </summary>
        static readonly List<Component> _rightComponentList = new List<Component>();

        /// <summary>
        /// 对比两个Prefab
        /// </summary>
        /// <param name="left"></param>
        /// <param name="right"></param>
        /// <returns></returns>
        public static GameObjectCompareInfo ComparePrefab(GameObject left, GameObject right)
        {
            if (left == null || right == null)
            {
                return new GameObjectCompareInfo("", 0, 0);
            }

            return CompareGameObject(left, right, "Root", 0, MissType.allExist);
        }

        /// <summary>
        /// 对比两个GameObject
        /// </summary>
        /// <param name="left"></param>
        /// <param name="right"></param>
        /// <param name="name"></param>
        /// <param name="depth"></param>
        /// <param name="missType">（左右对象）丢失状态</param>
        /// <param name="fileID"></param>
        /// <returns></returns>
        private static GameObjectCompareInfo CompareGameObject(GameObject left, GameObject right, string name,
            int depth, MissType missType)
        {
            GameObjectCompareInfo info = new GameObjectCompareInfo(name, depth, ++idCounter)
            {
                MissType = missType,
                LeftGameObject = left,
                RightGameObject = right,
            };

            if (missType == MissType.allExist)
            {
                CompareGameObject(left, right, ref info);
            }

            return info;
        }

        /// <summary>
        /// 对比两个GameObject
        /// </summary>
        /// <param name="left"></param>
        /// <param name="right"></param>
        /// <param name="info"></param>
        private static void CompareGameObject(GameObject left, GameObject right, ref GameObjectCompareInfo info)
        {
            if (left.activeSelf == right.activeSelf)
            {
                info.GameObjectCompare |= GameObjectCompareType.activeEqual;
            }

            if (left.CompareTag(right.tag))
            {
                info.GameObjectCompare |= GameObjectCompareType.tagEqual;
            }

            if (left.layer == right.layer)
            {
                info.GameObjectCompare |= GameObjectCompareType.layerEqual;
            }

            CompareChild(left, right, info);

            if (info.MissType == MissType.allExist)
            {
                CompareComponent(left, right, ref info);
            }
        }

        /// <summary>
        /// 对比子对象
        /// </summary>
        /// <param name="left"></param>
        /// <param name="right"></param>
        /// <param name="info"></param>
        private static void CompareChild(GameObject left, GameObject right, GameObjectCompareInfo info)
        {
            var leftChildCount = left.transform.childCount;
            var rightChildCount = right.transform.childCount;

            int leftIndex = 0;
            int rightIndex = 0;

            bool childCountEqual = true;
            bool childContentEqual = true;

            if (leftChildCount != rightChildCount)
            {
                childCountEqual = false;
            }

            while (leftIndex < leftChildCount || rightIndex < rightChildCount)
            {
                if (leftIndex >= leftChildCount)
                {
                    for (int i = rightIndex; i < rightChildCount; i++)
                    {
                        var rightChild = right.transform.GetChild(i);

                        var childInfo = AddChildInfo(info, null, rightChild.gameObject, rightChild.name,
                            MissType.missLeft);

                        if (!childInfo.AllEqual())
                        {
                            childContentEqual = false;
                        }
                    }

                    break;
                }
                else if (rightIndex >= rightChildCount)
                {
                    for (int i = leftIndex; i < leftChildCount; i++)
                    {
                        var leftChild = left.transform.GetChild(i);

                        var childInfo = AddChildInfo(info, leftChild.gameObject, null, leftChild.name,
                            MissType.missRight);

                        if (!childInfo.AllEqual())
                        {
                            childContentEqual = false;
                        }
                    }

                    break;
                }
                else
                {
                    var leftChild = left.transform.GetChild(leftIndex);

                    var index = -1;

                    for (int i = rightIndex; i < rightChildCount; i++)
                    {
                        var rightChild = right.transform.GetChild(i);

                        if (leftChild.name == rightChild.name)
                        {
                            index = i;
                            break;
                        }
                    }

                    if (index == -1)
                    {
                        var childInfo = AddChildInfo(info, leftChild.gameObject, null, leftChild.name,
                            MissType.missRight);

                        if (!childInfo.AllEqual())
                        {
                            childContentEqual = false;
                        }

                        leftIndex++;
                    }
                    else
                    {
                        Transform rightChild = null;
                        GameObjectCompareInfo childInfo = null;

                        for (int i = rightIndex; i < index; i++)
                        {
                            rightChild = right.transform.GetChild(i);

                            childInfo = AddChildInfo(info, null, rightChild.gameObject, rightChild.name,
                                MissType.missLeft);

                            if (!childInfo.AllEqual())
                            {
                                childContentEqual = false;
                            }
                        }

                        rightChild = right.transform.GetChild(index);

                        childInfo = AddChildInfo(info, leftChild.gameObject, rightChild.gameObject, leftChild.name,
                            MissType.allExist);

                        if (!childInfo.AllEqual())
                        {
                            childContentEqual = false;
                        }

                        leftIndex++;
                        rightIndex = index + 1;
                    }
                }
            }

            if (childCountEqual)
            {
                info.GameObjectCompare |= GameObjectCompareType.childCountEqual;
            }

            if (childContentEqual)
            {
                info.GameObjectCompare |= GameObjectCompareType.childContentEqual;
            }
        }

        /// <summary>
        /// 添加子对象信息
        /// </summary>
        /// <param name="parent"></param>
        /// <param name="left"></param>
        /// <param name="right"></param>
        /// <param name="name"></param>
        /// <param name="missType"></param>
        /// <returns></returns>
        private static GameObjectCompareInfo AddChildInfo(GameObjectCompareInfo parent, GameObject left,
            GameObject right, string name, MissType missType)
        {
            var childInfo = CompareGameObject(left, right, name, parent.Depth + 1, missType);

            childInfo.Parent = parent;

            parent.Children.Add(childInfo);

            return childInfo;
        }

        /// <summary>
        /// 对比组件
        /// </summary>
        /// <param name="left"></param>
        /// <param name="right"></param>
        /// <param name="info"></param>
        private static void CompareComponent(GameObject left, GameObject right, ref GameObjectCompareInfo info)
        {
            left.GetComponents(_leftComponentList);
            right.GetComponents(_rightComponentList);

            var leftCount = _leftComponentList.Count;
            var rightCount = _rightComponentList.Count;

            int leftIndex = 0;
            int rightIndex = 0;

            bool componentCountEqual = true;
            bool componentContentEqual = true;

            if (leftCount != rightCount)
            {
                componentCountEqual = false;
            }

            while (leftIndex < leftCount || rightIndex < rightCount)
            {
                if (leftIndex >= leftCount)
                {
                    for (int i = rightIndex; i < rightCount; i++)
                    {
                        var rightComponent = _rightComponentList[i];

                        var childInfo = AddComponentInfo(info, null, rightComponent, ComponentName(rightComponent),
                            MissType.missLeft);

                        if (!childInfo.AllEqual())
                        {
                            componentContentEqual = false;
                        }
                    }

                    break;
                }
                else if (rightIndex >= rightCount)
                {
                    for (int i = leftIndex; i < leftCount; i++)
                    {
                        var leftComponent = _leftComponentList[i];

                        var childInfo = AddComponentInfo(info, leftComponent, null, ComponentName(leftComponent),
                            MissType.missRight);

                        if (!childInfo.AllEqual())
                        {
                            componentContentEqual = false;
                        }
                    }

                    break;
                }
                else
                {
                    var leftComponent = _leftComponentList[leftIndex];

                    var index = -1;

                    for (int i = rightIndex; i < rightCount; i++)
                    {
                        var rightComponent = _rightComponentList[i];

                        // 缺失脚本的组件在 GetComponents 结果里是 null，取 GetType() 会 NRE
                        if (leftComponent != null && rightComponent != null &&
                            leftComponent.GetType() == rightComponent.GetType())
                        {
                            index = i;
                            break;
                        }
                    }

                    if (index == -1)
                    {
                        var childInfo = AddComponentInfo(info, leftComponent, null, ComponentName(leftComponent),
                            MissType.missRight);

                        if (!childInfo.AllEqual())
                        {
                            componentContentEqual = false;
                        }

                        leftIndex++;
                    }
                    else
                    {
                        Component rightComponent = null;
                        ComponentCompareInfo childInfo = null;

                        for (int i = rightIndex; i < index; i++)
                        {
                            // 必须用循环变量 i：原来固定取 rightIndex 会把同一个组件重复添加，
                            // 其余缺失组件永远不显示。
                            rightComponent = _rightComponentList[i];

                            childInfo = AddComponentInfo(info, null, rightComponent, ComponentName(rightComponent),
                                MissType.missLeft);

                            if (!childInfo.AllEqual())
                            {
                                componentContentEqual = false;
                            }
                        }

                        rightComponent = _rightComponentList[index];

                        childInfo = AddComponentInfo(info, leftComponent, rightComponent,
                            ComponentName(leftComponent), MissType.allExist);

                        if (!childInfo.AllEqual())
                        {
                            componentContentEqual = false;
                        }

                        leftIndex++;
                        rightIndex = index + 1;
                    }
                }
            }

            if (componentCountEqual)
            {
                info.GameObjectCompare |= GameObjectCompareType.componentCountEqual;
            }

            if (componentContentEqual)
            {
                info.GameObjectCompare |= GameObjectCompareType.componentContentEqual;
            }
        }

        /// <summary>
        /// 添加组件信息
        /// </summary>
        /// <param name="parent"></param>
        /// <param name="left"></param>
        /// <param name="right"></param>
        /// <param name="name"></param>
        /// <param name="missType"></param>
        /// <returns></returns>
        private static ComponentCompareInfo AddComponentInfo(GameObjectCompareInfo parent, Component left,
            Component right, string name, MissType missType)
        {
            var componentInfo = CompareComponent(left, right, name, parent.Depth, missType);

            componentInfo.Parent = parent;

            parent.Components.Add(componentInfo);

            return componentInfo;
        }

        /// <summary>
        /// 组件显示名：缺失脚本的组件在 GetComponents 结果里是 null，取不到类型名
        /// </summary>
        private static string ComponentName(Component component)
        {
            return component == null ? LC.Combine("Ppc_MissingScript") : component.GetType().FullName;
        }

        /// <summary>
        /// 比较时必须跳过的属性：它们指向组件自身或其 Prefab 归属，
        /// 左右两侧来自两个独立的 LoadPrefabContents 预览场景，实例必然不同，比较它们只会让 contentEqual 恒为 false。
        /// </summary>
        private static readonly HashSet<string> SkippedPropertyPaths = new HashSet<string>
        {
            "m_Script",
            "m_ObjectHideFlags",
            "m_CorrespondingSourceObject",
            "m_PrefabInstance",
            "m_PrefabAsset",
            "m_GameObject",
        };

        /// <summary>
        /// 对比组件
        /// </summary>
        /// <param name="left"></param>
        /// <param name="right"></param>
        /// <param name="name"></param>
        /// <param name="depth"></param>
        /// <param name="missType"></param>
        /// <returns></returns>
        private static ComponentCompareInfo CompareComponent(Component left, Component right, string name, int depth,
            MissType missType)
        {
            ComponentCompareInfo info = new ComponentCompareInfo(name, depth, ++idCounter);

            info.LeftComponent = left;
            info.RightComponent = right;

            info.MissType = missType;

            bool contentEqual = true;

            if (missType == MissType.allExist && left != null && right != null)
            {
                using (SerializedObject leftSO = new SerializedObject(left))
                using (SerializedObject rightSO = new SerializedObject(right))
                {
                    // 逐属性比较两侧同路径的值。原实现只遍历左侧属性、从未与右侧比较，
                    // contentEqual 恒 true，Prefab 组件差异永远不会显示，工具核心结论错误。
                    var property = leftSO.GetIterator();
                    bool enterChildren = true;

                    if (property.Next(true)) // 跳过 base
                    {
                        do
                        {
                            enterChildren = true;
                            var path = property.propertyPath;
                            if (string.IsNullOrWhiteSpace(path))
                                continue;

                            // m_Script 两侧相同（调用方已确保组件类型一致），其余自身/归属引用见 SkippedPropertyPaths
                            if (SkippedPropertyPaths.Contains(path))
                                continue;

                            var rightProp = rightSO.FindProperty(path);
                            if (rightProp == null)
                            {
                                // 右侧缺该属性 → 内容不等
                                contentEqual = false;
                                enterChildren = false;
                            }
                            else
                            {
                                if (property.propertyType == SerializedPropertyType.ObjectReference)
                                    enterChildren = false;

                                if (!SerializedPropertiesEqual(property, rightProp))
                                {
                                    contentEqual = false;
                                    enterChildren = false; // 属性不等时不必再比其子节点
                                }
                            }
                        } while (property.Next(enterChildren));
                    }
                }
            }

            if (contentEqual)
            {
                info.ComponentCompare |= ComponentCompareType.contentEqual;
            }

            return info;
        }

        /// <summary>
        /// 比较两个同路径 SerializedProperty 的值是否相等。
        /// 对象引用不比较实例 ID（两侧是两个预览场景里的不同实例），而是按资产路径比较。
        /// </summary>
        private static bool SerializedPropertiesEqual(SerializedProperty a, SerializedProperty b)
        {
            if (a.propertyType != b.propertyType) return false;

            switch (a.propertyType)
            {
                case SerializedPropertyType.Integer:
                    return a.intValue == b.intValue;
                case SerializedPropertyType.Boolean:
                    return a.boolValue == b.boolValue;
                case SerializedPropertyType.Float:
                    return Mathf.Approximately(a.floatValue, b.floatValue);
                case SerializedPropertyType.String:
                    return a.stringValue == b.stringValue;
                case SerializedPropertyType.Color:
                    return a.colorValue == b.colorValue;
                case SerializedPropertyType.Vector2:
                    return a.vector2Value == b.vector2Value;
                case SerializedPropertyType.Vector3:
                    return a.vector3Value == b.vector3Value;
                case SerializedPropertyType.Vector4:
                    return a.vector4Value == b.vector4Value;
                case SerializedPropertyType.Rect:
                    return a.rectValue == b.rectValue;
                case SerializedPropertyType.Bounds:
                    return a.boundsValue == b.boundsValue;
                case SerializedPropertyType.Quaternion:
                    return a.quaternionValue == b.quaternionValue;
                case SerializedPropertyType.Vector2Int:
                    return a.vector2IntValue == b.vector2IntValue;
                case SerializedPropertyType.Vector3Int:
                    return a.vector3IntValue == b.vector3IntValue;
                case SerializedPropertyType.RectInt:
                {
                    // RectInt 未重载 == 运算符，须逐字段比较
                    var ra = a.rectIntValue;
                    var rb = b.rectIntValue;
                    return ra.x == rb.x && ra.y == rb.y && ra.width == rb.width && ra.height == rb.height;
                }
                case SerializedPropertyType.BoundsInt:
                {
                    // BoundsInt 同样未重载 == 运算符，逐字段比较（Vector3Int 有 ==）
                    var ba = a.boundsIntValue;
                    var bb = b.boundsIntValue;
                    return ba.position == bb.position && ba.size == bb.size;
                }
                case SerializedPropertyType.Enum:
                    return a.enumValueIndex == b.enumValueIndex;
                case SerializedPropertyType.Character:
                case SerializedPropertyType.LayerMask:
                    return a.intValue == b.intValue;
                case SerializedPropertyType.AnimationCurve:
                {
                    // 不能比较引用：两个 Prefab 上的曲线是不同对象，数值相同也应判等。
                    var ca = a.animationCurveValue;
                    var cb = b.animationCurveValue;
                    if (ca == null || cb == null) return ReferenceEquals(ca, cb);
                    if (ca.length != cb.length) return false;
                    for (int i = 0; i < ca.length; i++)
                    {
                        var ka = ca[i];
                        var kb = cb[i];
                        if (!Mathf.Approximately(ka.time, kb.time) ||
                            !Mathf.Approximately(ka.value, kb.value) ||
                            !Mathf.Approximately(ka.inTangent, kb.inTangent) ||
                            !Mathf.Approximately(ka.outTangent, kb.outTangent))
                            return false;
                    }
                    return true;
                }
                case SerializedPropertyType.Gradient:
                {
                    // Gradient 无公开逐键比较接口，保守判为不等（可能误报，但不会漏报真实差异）
                    return false;
                }
                case SerializedPropertyType.ArraySize:
                    return a.intValue == b.intValue;
                case SerializedPropertyType.ObjectReference:
                {
                    // 两侧来自两个独立的 LoadPrefabContents 预览场景，实例 ID 必然不同，不能直接比 ID：
                    // 引用资产时按资产路径比较；引用预览场景内的对象时无法跨场景对应，保守判为不等。
                    var oa = a.objectReferenceValue;
                    var ob = b.objectReferenceValue;
                    if (oa == null && ob == null) return true;
                    if (oa == null || ob == null) return false;
                    if (oa == ob) return true;

                    string pathA = AssetDatabase.GetAssetPath(oa);
                    string pathB = AssetDatabase.GetAssetPath(ob);
                    if (!string.IsNullOrEmpty(pathA) || !string.IsNullOrEmpty(pathB))
                        return pathA == pathB;

                    return false;
                }
                case SerializedPropertyType.Generic:
                case SerializedPropertyType.FixedBufferSize:
                    // 容器/固定缓冲区本身无标量值，交给子节点递归比较
                    return true;
                default:
                    // 未知类型保守判定为不等，避免漏报差异
                    return false;
            }
        }
    }
}