namespace BimTd.Core
{
    public static class RequestPolicy
    {
        public static bool MayMutate(BridgeRequest request)
        {
            return request.operation == "rename_floor_plans" && request.dryRun == false ||
                request.operation == "execute_csharp" && request.compileOnly == false ||
                request.operation == "post_command" && request.execute == true;
        }
    }
}
