using System;

namespace ViewSplit
{
    sealed class Job
    {
        public string File;
        public string Output;
        public Plan Plan;

        public Job(string file)
        {
            File = file;
        }

        public Plan For(Sheet s)
        {
            if (Plan == null || Plan.W != s.W || Plan.H != s.H)
            {
                Plan = new Plan(s);
            }
            return Plan;
        }
    }
}
