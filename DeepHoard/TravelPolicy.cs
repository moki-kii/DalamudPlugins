namespace DeepHoard;

internal enum TravelAction { None, Meal, Sprint, Peloton }

internal sealed class TravelPolicy
{
    private long nextMeal, nextSpeed, nextAction;
    private bool awaitingMeal;
    public bool AwaitingMeal => awaitingMeal;
    public bool ActionLocked(long now) => now < nextAction;
    public bool CanCheckFood(long now, bool fed)
    {
        if (fed) awaitingMeal = false;
        return !fed && !awaitingMeal && now >= nextMeal && !ActionLocked(now);
    }

    public TravelAction ChooseSpeed(long now, bool moving,
        bool boosted, bool sprintReady, bool pelotonReady)
    {
        if (now < nextAction) return TravelAction.None;
        if (!moving || boosted || now < nextSpeed) return TravelAction.None;
        return sprintReady ? TravelAction.Sprint : pelotonReady ? TravelAction.Peloton : TravelAction.None;
    }

    public void Sent(long now, TravelAction action, bool accepted)
    {
        nextAction = now + 1500;
        if (action == TravelAction.Meal)
        {
            awaitingMeal = accepted;
            nextMeal = now + 15000;
        }
        else nextSpeed = now + 3000;
    }
}
