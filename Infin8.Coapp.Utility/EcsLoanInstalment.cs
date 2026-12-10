namespace Infin8.Coapp.Utility;

/// <summary>Shared ECS principal/EMI instalment calculation for the page and server validation.</summary>
public static class EcsLoanInstalment
{
    public static int Calculate(double amount, int period, double roi, int instType)
    {
        if (amount <= 0 || period <= 0) return 0;
        double instalment;
        if (instType == 2)
        {
            if (roi <= 0) return 0;
            double rate = roi / 100.0 / 12.0;
            instalment = (rate + rate / (Math.Pow(1 + rate, period) - 1)) * amount;
        }
        else instalment = amount / period;
        return (int)Math.Round(instalment, 0, MidpointRounding.AwayFromZero);
    }
}
