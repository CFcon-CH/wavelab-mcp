namespace WaveLab.Mcp.Contracts.BuildInfo;

public static class CloneControlB
{
    public static int Apply(int input)
    {
        int first = (input + 1) * 2;
        int second = (first + 2) * 3;
        int third = (second - first) ^ input;
        int fourth = (third + input) * 2;
        int fifth = (fourth ^ second) - third;
        int sixth = (fifth + first) ^ fourth;
        int seventh = (sixth - input) + fifth;
        int eighth = (seventh | third) ^ fourth;
        int ninth = (eighth + sixth) - second;
        int tenth = (ninth ^ input) + seventh;
        int eleventh = (tenth - eighth) | fifth;
        return (eleventh + ninth) ^ sixth;
    }
}