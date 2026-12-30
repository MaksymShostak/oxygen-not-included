#nullable enable
using System;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniPlayerTests
{
    internal sealed partial class WorkshopMediaRehearsal
    {
        private StorageDeliveryTrial? delivery;
        private string haulStage = "waiting";
        private int lastRender;
        private bool clearStarted;

        private void BeginHaulCommand()
        {
            rendering = true;
            CheckHaul();
            if (step == 13)
            {
                haulStage = "install";
                view!.Observe();
                delivery = StorageDeliveryTrial.StartWorkshopDirt(permit.Attempt, product, room!.Facts(true),
                    () => enabled && Game.Instance != null && guard.IsSelected && System.DateTime.UtcNow < permit.DeadlineUtc);
                StartDelivery();
            }
            else if (step == 15) haulStage = "confirm-hover";
            else if (step == 17)
            {
                haulStage = "clear";
                staging = view!.ClearRange().GetEnumerator();
            }
            else throw new InvalidOperationException("Unexpected delivery command.");
        }

        private void CheckHaul()
        {
            RequireHeld();
            if (delivery != null && !guard.Hauling && guard.HaulRuns == 1 && !clearStarted)
                delivery.WorkshopAvailableHot();
            // Stop before the host reserves its final 30 seconds for exit and recovery.
            if (rendering && permit.DeadlineUtc - System.DateTime.UtcNow <= TimeSpan.FromSeconds(35))
                throw new TimeoutException("The private delivery did not settle in time.");
        }

        private void StartDelivery()
        {
            CheckHaul();
            haulStage = step == 13 ? "cold-delivery" : "hot-delivery";
            guard.BeginHaul(speed!);
            view!.ReleaseHaulSpeedSelection(speed!);
            UnityEngine.Debug.Log($"[ONI Player Tests] Media haul started haul={haulStage} frame={Time.frameCount}");
        }

        private void RenderHaul()
        {
            CheckHaul();
            if (staging != null)
            {
                // First MoveNext clicks Clear synchronously. The last bounded check ran just above.
                clearStarted = true;
                if (staging.MoveNext()) return;
                staging.Dispose();
                staging = null;
                delivery!.WorkshopCleared();
                StartDelivery();
                return;
            }

            bool cleared = guard.HaulRuns == 2;
            if (guard.Hauling)
            {
                haulStage = cleared ? "hot-view" : "cold-view";
                if (cleared) view!.RequireCleared();
                else view!.Observe();
                haulStage = cleared ? "hot-evidence" : "cold-evidence";
                if (!delivery!.WorkshopReady(cleared)) return;
                CheckHaul();
                guard.EndHaul(speed!);
                double stopped = GameClock.Instance.GetTimeAsDouble();
                if (!(stopped > BitConverter.Int64BitsToDouble(timeBits)) || double.IsInfinity(stopped))
                    throw new InvalidOperationException("The delivery did not advance the colony clock.");
                timeBits = BitConverter.DoubleToInt64Bits(stopped);
                RequireHeld();
                lastRender = Time.renderedFrameCount;
                if (!cleared)
                {
                    haulStage = "hover";
                    var hot = delivery.WorkshopAvailableHot();
                    view!.BeginHotHover((int)hot["id"]!, (int)hot["cell"]!);
                }
                else haulStage = "hot-stored";
                return;
            }

            JObject? hover = null;
            if (cleared)
            {
                if (!delivery!.WorkshopReady(true)) throw new InvalidOperationException("The hot delivery changed.");
                view!.RequireCleared();
            }
            else if ((hover = view!.ObserveHotHover()) == null) return;
            if (!rendering || Time.renderedFrameCount <= lastRender) return;
            RequireHeld();
            var reply = Observation("media-haul-view", step + 1);
            reply["render"] = lastRender = Time.renderedFrameCount;
            reply["delivery"] = delivery!.WorkshopFacts(cleared);
            reply["hover"] = hover;
            request = channel.ExchangeAsync(reply);
            step += 2;
            rendering = false;
            haulStage = cleared ? "complete" : "hover-held";
        }

        private void FinishHaul()
        {
            bool cleared = step == 19;
            delivery!.WorkshopFacts(cleared);
            if (cleared) view!.RequireCleared();
            else if (view!.ObserveHotHover() == null) throw new InvalidOperationException("Lost the refused pile hold.");
            delivery.Dispose();
            if (!delivery.Detached) throw new InvalidOperationException("The delivery observers did not detach.");
        }
    }
}
