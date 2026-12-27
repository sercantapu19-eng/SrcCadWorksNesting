using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SrcCadWorks.Services;

internal static class SmartNestEngineTests
{
    private static int _passed;
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        _passed++;
    }

    private static IList<SmartNestPoint> Rect(double x, double y, double w, double h)
    {
        return new List<SmartNestPoint> {
            new SmartNestPoint(x,y), new SmartNestPoint(x+w,y),
            new SmartNestPoint(x+w,y+h), new SmartNestPoint(x,y+h)
        };
    }

    public static int Main()
    {
        // Inner contours must survive placement and DXF export; utilization uses net material area.
        var withHole = new SmartNestPart {
            Name = "DelikliPlaka", Quantity = 1, AllowRotation = false,
            OuterContour = Rect(0,0,40,40),
            InnerContours = new List<IList<SmartNestPoint>> { Rect(10,10,10,10) }
        };
        var holeResult = SmartNestEngine.Nest(new[] { withHole }, new SmartNestSettings {
            SheetWidth=50, SheetHeight=50, EdgeMargin=0, PartGap=0, Kerf=0
        });
        Assert(holeResult.Placements[0].InnerContours.Count == 1, "İç kontur yerleşimde kayboldu.");
        Assert(Math.Abs(holeResult.UsedPartArea - 1500) < 1e-6, "Net malzeme alanı yanlış hesaplandı.");
        string dxf = Path.Combine(Path.GetTempPath(), "SrcCadWorks_Nest_" + Guid.NewGuid().ToString("N") + ".dxf");
        try {
            SmartNestEngine.WriteDxf(dxf, holeResult);
            string content = File.ReadAllText(dxf);
            Assert(content.Contains("SMARTNEST_SHEET_1_HOLES"), "DXF çıktısında delik katmanı yok.");
        } finally { try { File.Delete(dxf); } catch { } }

        // A concave U contour leaves a genuine cavity; a small part may be placed in that cavity.
        var uShape = new SmartNestPart {
            Name="U", Quantity=1, AllowRotation=false,
            OuterContour=new List<SmartNestPoint> {
                new SmartNestPoint(0,0), new SmartNestPoint(100,0),
                new SmartNestPoint(100,100), new SmartNestPoint(70,100),
                new SmartNestPoint(70,30), new SmartNestPoint(30,30),
                new SmartNestPoint(30,100), new SmartNestPoint(0,100)
            }
        };
        var insert = new SmartNestPart { Name="CavityPart", Quantity=1, AllowRotation=false, OuterContour=Rect(0,0,20,20) };
        var concave = SmartNestEngine.Nest(new[] { uShape, insert }, new SmartNestSettings {
            SheetWidth=100, SheetHeight=100, EdgeMargin=0, PartGap=0, Kerf=0
        });
        Assert(concave.SheetCount == 1, "İçbükey U konturunun boşluğuna ikinci parça yerleştirilemedi.");

        // Gap must be enforced between separate part boundaries.
        var squares = new[] {
            new SmartNestPart { Name="A", AllowRotation=false, OuterContour=Rect(0,0,10,10) },
            new SmartNestPart { Name="B", AllowRotation=false, OuterContour=Rect(0,0,10,10) }
        };
        var spaced = SmartNestEngine.Nest(squares, new SmartNestSettings {
            SheetWidth=30, SheetHeight=10, EdgeMargin=0, PartGap=5, Kerf=0
        });
        Assert(spaced.SheetCount == 1, "5 mm aralıkla iki kare aynı levhaya sığmalı.");
        double dx = Math.Abs(spaced.Placements[0].X - spaced.Placements[1].X);
        Assert(dx >= 15 - 1e-6, "Parçalar arasında istenen aralık korunmadı.");

        Console.WriteLine("SmartNestEngine tests: " + _passed + "/6 PASS");
        return 0;
    }
}