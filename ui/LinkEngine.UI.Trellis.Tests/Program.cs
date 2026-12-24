using LinkEngine.UI.Trellis.Tests;

CoreTests.Run();
DockTests.Run();
Console.WriteLine($"RESULT: {(Test.Failed == 0 ? "PASS" : "FAIL")} ({Test.Passed} checks, {Test.Failed} failed)");
return Test.Failed == 0 ? 0 : 1;
