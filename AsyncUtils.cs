
class AsyncUtils
{
    public static List<Task> RunTaskByWorkersAsync(Func<Task> task, int numWorkers)
    {
        var tasks = new List<Task>();
        for (int i = 0; i < numWorkers; i++)
        {
            tasks.Add(Task.Run(async () => { await task(); }));
        }
        return tasks;
    }
}