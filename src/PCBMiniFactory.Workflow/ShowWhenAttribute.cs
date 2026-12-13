using System;
using System.Linq;
using System.Reflection;

namespace PCBMiniFactory.Workflow
{
    /// <summary>
    /// Eine Einstellung ist nur relevant, wenn eine andere Eigenschaft desselben Objekts einen der Werte hat,
    /// z. B. die Fräserfelder der Maske nur beim Freikratzen. Oberflächen blenden sie sonst aus.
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

        /// <summary>Ob die Eigenschaft beim aktuellen Zustand von <paramref name="target"/> relevant ist: alle Bedingungen erfüllt.</summary>
        public static bool IsRelevant(object target, PropertyInfo property) =>
            property.GetCustomAttributes<ShowWhenAttribute>().All(a => a.IsVisible(target))
            && property.GetCustomAttributes<ShowWhenAboveAttribute>().All(a => a.IsVisible(target));
    }

    /// <summary>Eine Einstellung ist nur relevant, wenn eine Zahl desselben Objekts größer als die Schwelle ist, z. B. erst ab zwei Durchgängen.</summary>
    [AttributeUsage(AttributeTargets.Property, AllowMultiple = true)]
    public sealed class ShowWhenAboveAttribute : Attribute
    {
        public ShowWhenAboveAttribute(string property, double threshold)
        {
            Property = property;
            Threshold = threshold;
        }

        public string Property { get; }
        public double Threshold { get; }

        public bool IsVisible(object target) =>
            target.GetType().GetProperty(Property)?.GetValue(target) is IConvertible value
            && Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture) > Threshold;
    }
}
