namespace K10.Shipyard
{
    /// <summary>
    /// What the Shipyard window edits, from the three places it lives: the project (ShipyardProject), this clone
    /// (ShipyardMachine) and this computer (ShipyardGlobal). The window draws these and writes them back when they
    /// change; a window showing the mock draws the mock's and writes nothing.
    /// </summary>
    public sealed class ShipyardFields
    {
        public uint appId, depotId;
        public string exeName, uploadDefine, branch;
        public string account, steamCmd, backupBase;
        public string outputRoot;
        public bool tagBuilds, commitShipLog, raisePatch;

        public static ShipyardFields Read()
        {
            var project = ShipyardProject.instance;
            var machine = ShipyardMachine.instance;
            return new ShipyardFields
            {
                appId = project.appId,
                depotId = project.depotId,
                exeName = project.exeName,
                uploadDefine = project.uploadDefine,
                branch = project.branch,
                account = ShipyardGlobal.Account,
                steamCmd = ShipyardGlobal.SteamCmd,
                backupBase = ShipyardGlobal.BackupBase,
                outputRoot = machine.outputRoot,
                tagBuilds = machine.tagBuilds,
                commitShipLog = machine.commitShipLog,
                raisePatch = machine.raisePatch,
            };
        }

        public void Write()
        {
            var project = ShipyardProject.instance;
            var machine = ShipyardMachine.instance;
            project.appId = appId;
            project.depotId = depotId;
            project.exeName = exeName;
            project.uploadDefine = uploadDefine;
            project.branch = branch;
            machine.outputRoot = outputRoot;
            machine.tagBuilds = tagBuilds;
            machine.commitShipLog = commitShipLog;
            machine.raisePatch = raisePatch;
            // each saves only when it changed
            ShipyardGlobal.Account = account;
            ShipyardGlobal.SteamCmd = steamCmd;
            ShipyardGlobal.BackupBase = backupBase;
            project.Save();
            machine.Save();
        }
    }
}
