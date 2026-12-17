using FireAlt.Core.Inspectors;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace FireAlt.Core.Editor.Inspectors
{
    [CustomPropertyDrawer(typeof(InlineScriptableObjectAttribute))]
    [NoAutoStaticsCleanup]
    public class InlineScriptableObjectPropertyDrawer : PropertyDrawer
    {
        private const string SCRIPT_PROPERTY_NAME = "m_Script";
        private const string IMGUI_INSPECTOR_CLASS = "unity-inspector-element--imgui";

        private static readonly System.Type GenericInspectorType =
            typeof(UnityEditor.Editor).Assembly.GetType("UnityEditor.GenericInspector");

        public override VisualElement CreatePropertyGUI(SerializedProperty property)
        {
            var container = new VisualElement();
            container.TryAddStyleSheet(DrawerStyleResources.CommonStyleSheet);
            container.TryAddStyleSheet(DrawerStyleResources.InlineScriptableObjectStyleSheet);
            container.AddToClassList("kras-inline-so-root");

            if (property.propertyType != SerializedPropertyType.ObjectReference)
            {
                container.Add(new Label("InlineScriptableObjectAttribute can only be used on Object references."));
                container.Add(new PropertyField(property));
                return container;
            }

            var fieldType = fieldInfo?.FieldType;
            if (fieldType == null || !typeof(ScriptableObject).IsAssignableFrom(fieldType))
            {
                container.Add(new Label("InlineScriptableObjectAttribute can only be used on ScriptableObject fields."));
                container.Add(new PropertyField(property));
                return container;
            }

            var objectField = new ObjectField(property.displayName)
            {
                objectType = fieldType,
                value = property.objectReferenceValue,
            };

            objectField.AddToClassList(BaseField<Object>.alignedFieldUssClassName);
            objectField.AddToClassList("kras-inline-so-object-field");
            objectField.labelElement?.AddToClassList("kras-inline-so-object-field-label");

            var headerContainer = new VisualElement();
            headerContainer.AddToClassList("kras-drawer-box-header");
            headerContainer.Add(objectField);

            var bodyContainer = new VisualElement();
            bodyContainer.AddToClassList("kras-drawer-box-body");

            container.Add(headerContainer);
            container.Add(bodyContainer);

            objectField.RegisterValueChangedCallback(change =>
            {
                property.objectReferenceValue = change.newValue;
                property.serializedObject.ApplyModifiedProperties();
                Rebuild(bodyContainer, objectField, property);
            });

            container.TrackPropertyValue(property, _ => Rebuild(bodyContainer, objectField, property));
            Rebuild(bodyContainer, objectField, property);

            return container;
        }

        private static void Rebuild(VisualElement bodyContainer, ObjectField objectField, SerializedProperty property)
        {
            objectField.SetValueWithoutNotify(property.objectReferenceValue);
            bodyContainer.Clear();

            if (property.hasMultipleDifferentValues)
            {
                AddSubtleInfoLabel(bodyContainer, "Multiple different values.");
                return;
            }

            if (property.objectReferenceValue == null)
            {
                return;
            }

            if (property.objectReferenceValue is not ScriptableObject)
            {
                AddSubtleInfoLabel(bodyContainer, "Assigned reference is not a ScriptableObject.");
                return;
            }

            if (!TryAddCustomInspector(bodyContainer, property.objectReferenceValue))
            {
                AddPropertyFields(bodyContainer, property.objectReferenceValue);
            }
        }

        private static bool TryAddCustomInspector(VisualElement parent, Object target)
        {
            var editor = UnityEditor.Editor.CreateEditor(target);
            if (editor.GetType() == GenericInspectorType)
            {
                Object.DestroyImmediate(editor);
                return false;
            }

            var inspector = new InspectorElement(editor);
            inspector.RegisterCallback<GeometryChangedEvent>(_ => RemoveImguiMargins(inspector, editor));
            inspector.RegisterCallback<DetachFromPanelEvent>(_ => Object.DestroyImmediate(editor));
            parent.Add(inspector);
            return true;
        }

        // InspectorElement pads IMGUI editors with the inspector window's margins, which indent them inside the box.
        // Whether the editor is IMGUI is only known once the element has built its content.
        private static void RemoveImguiMargins(InspectorElement inspector, UnityEditor.Editor editor)
        {
            if (!editor || !editor.UseDefaultMargins() || !inspector.ClassListContains(IMGUI_INSPECTOR_CLASS))
            {
                return;
            }

            var margins = EditorStyles.inspectorDefaultMargins.padding;
            inspector.style.marginLeft = -margins.left;
            inspector.style.marginRight = -margins.right;
        }

        private static void AddPropertyFields(VisualElement parent, Object target)
        {
            var serializedObject = new SerializedObject(target);
            var iterator = serializedObject.GetIterator();
            var enterChildren = true;
            while (iterator.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (iterator.name == SCRIPT_PROPERTY_NAME)
                {
                    continue;
                }

                var child = iterator.Copy();
                var childField = new PropertyField(child);
                childField.Bind(serializedObject);
                parent.Add(childField);
            }
        }

        private static void AddSubtleInfoLabel(VisualElement parent, string text)
        {
            var label = new Label(text);
            label.AddToClassList("kras-inline-so-info-label");
            parent.Add(label);
        }
    }
}
