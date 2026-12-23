using System;
using System.Threading;
using System.Threading.Tasks;
using DOL.GS;
using NUnit.Framework;

namespace DOL.UnitTests
{
    [TestFixture, NonParallelizable]
    public sealed class UT_ConcurrentDamage
    {
        // Hold the first write briefly to expose two attacks reading the same starting HP.
        // With serialized updates the second write can only start after the first completes.
        private sealed class Target : GameNPC
        {
            private int _hp = 953;
            public CountdownEvent Writes { get; set; }

            public override int MaxHealth => 1000;
            public override bool IsAlive => Health > 0;
            public override int Health
            {
                get => Volatile.Read(ref _hp);
                set
                {
                    if (Writes is { } writes && !writes.Signal())
                        writes.Wait(TimeSpan.FromMilliseconds(300));

                    Volatile.Write(ref _hp, Math.Clamp(value, 0, MaxHealth));
                }
            }
        }

        [Test]
        public void FullTurretGroupKeepsAllRepeatedHitsAndRegenTicks()
        {
            using var language = new PetTestLanguageScope();
            using var server = new EpicTestServerScope();
            var target = new Target { ObjectState = GameObject.eObjectState.Active };
            try
            {
                // Ten turrets for fifteen volleys. Neither a full heal nor a death can clip these values.
                Parallel.For(0, 10, _ =>
                {
                    for (int volley = 0; volley < 15; ++volley)
                        target.TakeDamage(null, eDamageType.Body, 4, 0);

                    target.ChangeHealth(target, eHealthChangeType.Regenerate, 3);
                });

                Assert.That(target.Health, Is.EqualTo(953 - 10 * 15 * 4 + 10 * 3));
            }
            finally
            {
                ServiceObjectStore.Remove(target.effectListComponent);
            }
        }

        [TestCase(false, 755)]
        [TestCase(true, 855)]
        public void SameTickHitCountsAlongsideOtherDamageOrRegeneration(bool regenerate, int expected)
        {
            using var language = new PetTestLanguageScope();
            using var server = new EpicTestServerScope();
            using var start = new Barrier(2);
            using var writes = new CountdownEvent(2);
            var target = new Target { ObjectState = GameObject.eObjectState.Active, Writes = writes };
            try
            {
                Task Run(Action action) => Task.Factory.StartNew(() =>
                {
                    if (!start.SignalAndWait(TimeSpan.FromSeconds(5)))
                        throw new TimeoutException("Both damage workers should start together.");
                    action();
                }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

                // Two Forest's Core hits from the level 70 trial, with part of the first hit as a critical.
                Task first = Run(() => target.TakeDamage(null, eDamageType.Body, 101, 20));
                Task second = Run(() =>
                {
                    if (regenerate)
                        target.ChangeHealth(target, eHealthChangeType.Regenerate, 23);
                    else
                        target.TakeDamage(null, eDamageType.Body, 77, 0);
                });

                Task.WaitAll(first, second);
                Assert.That(writes.IsSet, Is.True);
                Assert.That(target.Health, Is.EqualTo(expected));
            }
            finally
            {
                ServiceObjectStore.Remove(target.effectListComponent);
            }
        }
    }
}
