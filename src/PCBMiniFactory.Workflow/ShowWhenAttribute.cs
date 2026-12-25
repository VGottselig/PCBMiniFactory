using System;
using System.Linq;
using System.Reflection;

namespace PCBMiniFactory.Workflow
{
    /// <summary>
    /// A setting is only relevant if another property of the same object has one of the values,
    /// e.g. the cutter fields of the mask only when scraping. User interfaces hide it otherwise.
    /// </summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
    public sealed class ShowWhenAttribute : Attribute
    {
        public ShowWhenAttribute(string property, params object[] values)
        {
            Property = property;
            Values = values;
        }

        public string Property { get; }
        public object[] Values { get; }

        public bool IsVisible(object target)
        {
            object value = target.GetType().GetProperty(Property)?.GetValue(target);
            return Values.Any(v => Equals(v, value));
        }

        /// <summary>Whether the property is relevant for the current state of <paramref name="target"/>: all conditions met.</summary>
        public static bool IsRelevant(object target, PropertyInfo property) =>
            property.GetCustomAttributes<ShowWhenAttribute>().All(a => a.IsVisible(target));
    }
}
