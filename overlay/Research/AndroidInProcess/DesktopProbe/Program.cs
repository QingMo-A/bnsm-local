using Bnsm.Server;
string root=Path.GetFullPath(args[0]);
string workspace=Path.Combine(root,"Verification/android-inprocess-desktop");
try{Console.WriteLine(await InProcessResearchHost.Run(Path.Combine(root,"WindowsPreview"),workspace,Console.WriteLine));}
finally{await InProcessResearchHost.Stop();}
