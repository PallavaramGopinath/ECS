namespace Infin8.Coapp.Utility;

public static class ReferenceTypes
{
    public static IReadOnlyDictionary<int, string> Names { get; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<int, string>(new Dictionary<int, string>
        {
            [1] = "Community",
            [2] = "Designation",
            [3] = "Pay Office",
            [4] = "Caste",
            [5] = "Occupation",
            [6] = "Religion",
            [7] = "SRO",
            [8] = "Revenue Village",
            [9] = "Farmer Type",
            [12] = "Jewel Ornament Names"
        });

    public static string GetName(int type) => Names.GetValueOrDefault(type, $"Type {type}");
}
