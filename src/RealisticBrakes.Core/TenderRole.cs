namespace RealisticBrakes.Core
{
 public static class TenderRole
    {
        /// <summary>
        /// Whether a tender follows its engine: unless its front coupler is
        /// coupled to a car without a compressor, which is no engine. A
        /// tender with nothing at its front keeps following, as before, so
        /// one uncoupled from its engine doesn't change over.
        /// </summary>
        /// <param name="frontCoupled">Whether a car is coupled at the tender's front.</param>
        /// <param name="frontIsEngine">Whether that car has a compressor: an engine.</param>
        public static bool FollowsEngine(bool frontCoupled, bool frontIsEngine) => !frontCoupled || frontIsEngine;
    }
}
