namespace DeepHoard;

internal enum TravelAction { None, Meal, Sprint, Peloton }

internal sealed class TravelPolicy
{
    private long nextMeal, nextSpeed, nextAction;
    private bool awaitingMeal;
    public bool CanCheckFood(long now, bool fed)
    {
        if (fed) awaitingMeal = false;
        return !fed && !awaitingMeal && now >= nextMeal;
    }

    public TravelAction Choose(long now, bool mealReady, bool moving,
        bool boosted, bool sprintReady, bool pelotonReady)
    {
        if (now < nextAction) return TravelAction.None;
        if (mealReady && !awaitingMeal && now >= nextMeal) return TravelAction.Meal;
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
