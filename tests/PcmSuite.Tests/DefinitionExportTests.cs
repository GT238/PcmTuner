using PcmSuite.Tune;
using PcmSuite.Tuning.Core.Models;
using Xunit;

namespace PcmSuite.Tests;

public class DefinitionExportTests
{
    private static TableDefinition Sample(string name, uint address) => new()
    {
        Name = name, Address = address, ElementBits = 16, Rows = 3, Columns = 2, IsSigned = true, IsBigEndian = false,
        ZUnits = "kPa", XUnits = "RPM", YUnits = "TPS %", ScalingEquation = "X*0.5+32", DecimalPlaces = 1,
        Category = "Fuel", Description = "Has a comma, \"quotes\" and\na line break",
    };

    [Fact]
    public void An_exported_definition_imports_back_unchanged()
    {
        var original = new[] { Sample("Base VE", 0x1A2B0), Sample("Second, with comma", 0x2000) };
        original[1].Mask = 0x40;
        string csv = DelimitedDefinitionExport.Build(original);

        var back = DelimitedDefinitionImport.Parse(csv, ',', null, true, 0, out var problems);
        Assert.Empty(problems);
        Assert.Equal(2, back.Count);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(original[i].Name, back[i].Name);
            Assert.Equal(original[i].Address, back[i].Address);
            Assert.Equal(original[i].ElementBits, back[i].ElementBits);
            Assert.Equal(original[i].Rows, back[i].Rows);
            Assert.Equal(original[i].Columns, back[i].Columns);
            Assert.Equal(original[i].IsSigned, back[i].IsSigned);
            Assert.Equal(original[i].IsBigEndian, back[i].IsBigEndian);
            Assert.Equal(original[i].ZUnits, back[i].ZUnits);
            Assert.Equal(original[i].XUnits, back[i].XUnits);
            Assert.Equal(original[i].YUnits, back[i].YUnits);
            Assert.Equal(original[i].ScalingEquation, back[i].ScalingEquation);
            Assert.Equal(original[i].DecimalPlaces, back[i].DecimalPlaces);
            Assert.Equal(original[i].Mask, back[i].Mask);
            Assert.Equal(original[i].Category, back[i].Category);
            Assert.Equal(original[i].Description, back[i].Description);
        }
    }
}
