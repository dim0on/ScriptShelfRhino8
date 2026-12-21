namespace ScriptShelfRhino8.Services
{
    internal sealed class ScriptEntry
    {
        public string FullPath { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public bool IsRunnable { get; set; }
        public string Status { get; set; }
    }
}
