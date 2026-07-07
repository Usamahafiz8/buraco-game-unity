public enum CardAnimationType
{
    Default,
    HandToMeld,
    HandToDiscard,
    DeckToHand,
    DeckToDiscard,
    DeckToPot,
    PotToHand,
    PotToDeck,
    MeldToMeld,        // existing cards shifting inside meld
    DiscardToHand,     // taking discard pile
    TossReveal,        // opening toss card flip
    TossDestroy,       // opening toss card fade out
    DeckTransfer,      // deck image sliding to draw button
    PotImageHide,      // pot image fading out
    HandReflow,        // hand cards reshuffling position
    DiscardReflow,     // discard pile restack
}