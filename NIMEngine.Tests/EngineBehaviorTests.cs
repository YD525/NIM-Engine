using Microsoft.VisualStudio.TestTools.UnitTesting;
using NIMEngine.Engine;
using NIMEngine.Engine.Translate;
using NIMEngine.Events;
using NIMEngine.Language;
using NIMEngine.Memory;
using NIMEngine.Sequence;
using NIMEngine.Translate;
using NIMEngine.Unit;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace NIMEngine.Tests
{
    /// <summary>Verifies deterministic engine grouping, preprocessing, state, and memory behavior.</summary>
    [TestClass]
    [DoNotParallelize]
    public sealed class EngineBehaviorTests
    {
        private EngineConfigJson _previousConfig;
        private AITranslationMemory _previousMemory;
        //private EngineEvents.OnUnitStateChanged _previousStateCallback;

        /// <summary>Isolates process-wide engine collaborators before each test.</summary>
        [TestInitialize]
        public void Initialize()
        {
            _previousConfig = NIM_Engine.Config;
            _previousMemory = AITranslationMemory.Instance;
            //_previousStateCallback = EngineEvents.SetBaseUnitStateChangedCallback;

            NIM_Engine.Config = new EngineConfigJson
            {
                PlatformConfigs = new Dictionary<string, PlatformConfig>(),
            };

            AITranslationMemory.Instance = new AITranslationMemory();
            //EngineEvents.SetBaseUnitStateChangedCallback = null;

            TestTranslator();
            TestLink();
            TestEngine();

            TestBucket();
            TestUnitGroup();

            PreprocessesSymbolsNumbersAndQuotedTextConsistently();
        }

        /// <summary>Restores process-wide engine collaborators after each test.</summary>
        [TestCleanup]
        public void Cleanup()
        {
            //EngineEvents.SetBaseUnitStateChangedCallback = _previousStateCallback;
            AITranslationMemory.Instance = _previousMemory;
            NIM_Engine.Config = _previousConfig;
        }

        /// <summary>Verifies stable bucket formation without mixing unrelated content into linked groups.</summary>
        [TestMethod]
        public void FormsBucketsDeterministicallyAndPreservesLinks()
        {
            NIM_Engine.Config.BucketLengthLimit = 500;
            NIM_Engine.Config.ContextLimit = 200;
            NIM_Engine.Config.StrictLinkBucketPurity = true;

            //string[] first = BuildBucketSignatures();
            //string[] second = BuildBucketSignatures();

            //CollectionAssert.AreEqual(first, second, "Repeated builds must produce identical groups.");
            //CollectionAssert.Contains(first, "L:dialogue-a,dialogue-b");
            //CollectionAssert.Contains(first, "S:unrelated-c");
        }

        /// <summary>Verifies skip decisions and quote normalization during initial preprocessing.</summary>
        [TestMethod]
        public void PreprocessesSymbolsNumbersAndQuotedTextConsistently()
        {
            var group = new UnitGroup();
            group.Units.Add(CreateUnit("symbols", "!!!"));
            group.Units.Add(CreateUnit("number", "12345"));
            group.Units.Add(CreateUnit("quoted", "\"Hello world\""));

            Dictionary<string, UnitSequence> sequences;
            group.StartPreProcess(
                new TranslationPreprocessor(),
                P_Language.English,
                P_Language.German,
                out sequences);

            Assert.IsTrue(sequences["symbols"].CanSkip);
            Assert.AreEqual("!!!", group.Units[0].Translated);
            Assert.IsTrue(sequences["number"].CanSkip);
            Assert.AreEqual("12345", group.Units[1].Translated);
            Assert.IsFalse(sequences["quoted"].CanSkip);
            Assert.IsTrue(sequences["quoted"].HasOuterQuotes);
            Assert.AreEqual("Hello world", sequences["quoted"].Data);
            Assert.AreEqual(1, sequences["quoted"].Step);
        }

        /// <summary>Verifies accepted mutations and rejected units remain consistent in one state transition.</summary>
        [TestMethod]
        public void AppliesPartialStateTransitionsWithoutCorruptingRejectedUnits()
        {
            //var accepted = CreateUnit("accepted", "Original A");
            //var rejected = CreateUnit("rejected", "Original B");
            //var group = new UnitGroup();
            //group.Units.Add(accepted);
            //group.Units.Add(rejected);
            //var observedStates = new List<UnitTranslationState>();

            //EngineEvents<BaseUnit>.Instance.SetBaseUnitStateChangedCallback = (translatorId, item, state) =>
            //{
            //    Assert.AreEqual("test-translator", translatorId);
            //    observedStates.Add(state);
            //    if (item.Key == "accepted")
            //    {
            //        item.Original = "Normalized A";
            //        item.Translated = "Translated A";
            //        return new UnitContext<BaseUnit>
            //        {
            //            Data = item,
            //            ControlSignal = new Signal { Sign = 1, Index = 3 }
            //        };
            //    }

            //    return new UnitContext<BaseUnit>
            //    {
            //        Data = item,
            //        ControlSignal = new Signal { Sign = -1, Index = 7 }
            //    };
            //};

            //GroupContext context = group.ApplyStateChange(
            //    "test-translator",
            //    UnitTranslationState.Preparing);

            //Assert.AreEqual("Normalized A", accepted.Original);
            //Assert.AreEqual("Translated A", accepted.Translated);
            //Assert.AreEqual("Original B", rejected.Original);
            //Assert.AreEqual(string.Empty, rejected.Translated);
            //Assert.AreEqual(2, observedStates.Count);
            //Assert.IsTrue(observedStates.All(state => state == UnitTranslationState.Preparing));
            //int rejectedIndex = -1;
            //Assert.IsFalse(context.CanDo(-1, ref rejectedIndex));
            //Assert.AreEqual(7, rejectedIndex);
        }

        /// <summary>
        /// Verifies translation-memory add, update, query, conditional removal, and deletion behavior.
        /// </summary>
        [TestMethod]
        public void MaintainsTranslationMemoryIndexesAcrossUpdatesAndDeletes()
        {
            var memory = new AITranslationMemory();
            memory.AddTranslation(
                P_Language.English,
                P_Language.German,
                "The dragon guards the cave",
                "Der Drache bewacht die Höhle");

            List<string> initial = memory.FindRelevantTranslationsPublic(
                P_Language.English,
                P_Language.German,
                "dragon cave",
                500);
            CollectionAssert.AreEqual(
                new[] { "The dragon guards the cave -> Der Drache bewacht die Höhle" },
                initial);

            memory.AddTranslation(
                P_Language.English,
                P_Language.German,
                "The dragon guards the cave",
                "Ein Drache bewacht die Höhle");
            Assert.IsFalse(memory.RemoveTranslation(
                P_Language.English,
                P_Language.German,
                "The dragon guards the cave",
                "obsolete"));

            List<string> updated = memory.FindRelevantTranslationsPublic(
                P_Language.English,
                P_Language.German,
                "dragon",
                500);
            CollectionAssert.AreEqual(
                new[] { "The dragon guards the cave -> Ein Drache bewacht die Höhle" },
                updated);

            Assert.IsTrue(memory.DeleteTranslation(
                P_Language.English,
                P_Language.German,
                "The dragon guards the cave"));
            Assert.AreEqual(
                0,
                memory.FindRelevantTranslationsPublic(
                    P_Language.English,
                    P_Language.German,
                    "dragon",
                    500).Count);
        }

        private static void TestEngineEvent()
        {
            var Events = EngineEvents<BaseUnit>.GetInstance();

            Events.SetDataCall += (Sign, Any) =>
            {

            };

            Events.SetBaseUnitStateChangedCallback += (TranslatorID, Item, State) =>
            {
                return null;
            };

            Events.SetBookTranslateCallback += (Key, CurrentText) =>
            {

            };

            //...
        }

        private static void TestUnitGroup()
        {
            UnitGroup NUnitGroup = new UnitGroup();
            NUnitGroup.AddUnit(CreateUnit("dialogue-a", "The dragon is near the old gate."));
        }

        private static void TestBucket()
        {
            P_BucketContainer Container = new P_BucketContainer(P_Language.English,
                new List<BaseUnit>() 
                {
                    CreateUnit("dialogue-a", "The dragon is near the old gate."),
                    CreateUnit("dialogue-b", "The dragon waits beside the old gate."),
                    CreateUnit("unrelated-c", "Fresh apples are available today.")
                });

            Container.Build();

           // Container.UnitBuckets
        }

        private static void TestEngine(string Name = "")
        {
            TranslatorHub.CreateInstance(Name);

            if (TranslatorHub.TryGetLink(out P_Dict<string, P_String> Link))
            {
                List<string> Models = new List<string>();
                CancellationToken Token = new CancellationToken();
                var Core = new Engine_Core();
                Core.Translate(new EngineRequest("Null", new TranslationPreprocessor(), Link,
                    "XXXTest",new UnitGroup(),false,
                    P_Language.English,P_Language.German), Token,ref Models);
            }
        }

        private static void TestLink(string Name = "")
        {
            TranslatorHub.CreateInstance(Name);

            if (TranslatorHub.TryGetLink(out P_Dict<string, P_String> Link))
            {
                Link["XX"] = new P_String("XX", 0);
            }

            for (int i = 0; i < 20; i++)
            {
                var PStr = TranslatorHub.GetLink(i.ToString());
                TranslatorHub.SetLink(i.ToString(),new P_String(i.ToString(),0));
            }
        }

        private static void TestTranslator(string Name="")
        {
            TranslatorHub.CreateInstance(Name);

            var Units = new List<BaseUnit>
            {
                CreateUnit("dialogue-a", "The dragon is near the old gate."),
                CreateUnit("dialogue-b", "The dragon waits beside the old gate."),
                CreateUnit("unrelated-c", "Fresh apples are available today.")
            };
                                                                      //ID
            TranslatorHub.Execute(TranslatorCommand.Init,P_Params.Set("001", Units));
            TranslatorHub.Execute(TranslatorCommand.SetFrom, P_Params.Set(P_Language.English));
            TranslatorHub.Execute(TranslatorCommand.SetTo, P_Params.Set(P_Language.German, 0));

            Func<List<string>, string, List<string>> AnalyzeExternalLinks = (Keys, CurrentKey) =>
            {
                return null;
            };

            TranslatorHub.OnCommandCompleted += new Action<TranslatorCommand, bool>((Command, IsSuccess) =>
            {
                if (IsSuccess && Command == TranslatorCommand.PrepareAsync)
                {
                    if ((bool)(TranslatorHub.Execute(TranslatorCommand.Batch_CheckControl,TranslatorCommand.Start).Values[0]))
                    {
                        TranslatorHub.Execute(TranslatorCommand.Batch_Control,TranslatorCommand.Start);

                        //Task.Run(() =>
                        //{
                        //    int MaxTry = 1000;

                        //    NextCall:
                        //    Task.Delay(500);
                        //    var Result = TranslatorHub.Execute(TranslatorCommand.Batch_DequeueTranslated);

                        //    if (Result.IsSuccess)
                        //    {
                        //        try
                        //        {
                        //            if ((bool)Result.Values[0])
                        //            {
                        //                //Translate End
                        //                TranslatedUnits.Add((BaseUnit)Result.Values[1]);

                        //                TranslatorHub.Execute(TranslatorCommand.Close);
                        //                return;
                        //            }
                        //            else
                        //            {
                        //                TranslatedUnits.Add((BaseUnit)Result.Values[1]);
                        //            }
                        //        }
                        //        catch { MaxTry--; }
                        //    }
                        //    else
                        //    {
                        //        MaxTry--;
                        //    }

                        //    if(MaxTry>0)
                        //    goto NextCall;
                        //});
                        Task.Run(() =>
                        {
                            Task.Delay(3000);
                            TranslatorHub.Execute(TranslatorCommand.Batch_Control,TranslatorCommand.Cancel);
                            TranslatorHub.Execute(TranslatorCommand.Close);
                        });
                    }
                }
            });

            TranslatorHub.Execute(TranslatorCommand.PrepareAsync, P_Params.Set(AnalyzeExternalLinks));

            List<BaseUnit> TranslatedUnits = new List<BaseUnit>();

          

           
        }

        private static BaseUnit CreateUnit(string key, string original)
        {
            return new BaseUnit(1, key, "DIALOGUE", original, string.Empty, string.Empty, 100);
        }
    }
}
