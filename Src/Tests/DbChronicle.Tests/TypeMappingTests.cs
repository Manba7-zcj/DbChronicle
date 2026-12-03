using System;

using DbChronicle.Common.Enums;
using DbChronicle.Compilation.Dialects;

using Xunit;

namespace DbChronicle.Tests
{
    public class TypeMappingTests
    {
        [Fact]
        public void Resolve_ShouldMapDateTimeToDatetime_AndDateTimeOffsetToTimestamp()
        {
            var mysql = TypeMapper.Load("mysql");

            Assert.Equal("DATETIME", mysql.Resolve(LogicalType.DateTime, null, null, null, false));
            Assert.Equal("TIMESTAMP", mysql.Resolve(LogicalType.DateTimeOffset, null, null, null, false));

            var pg = TypeMapper.Load("postgresql");
            Assert.Equal("TIMESTAMP", pg.Resolve(LogicalType.DateTime, null, null, null, false));
            Assert.Equal("TIMESTAMPTZ", pg.Resolve(LogicalType.DateTimeOffset, null, null, null, false));
        }

        [Fact]
        public void TryResolveLogical_ShouldDistinguishMysqlDatetimeAndTimestamp()
        {
            var mysql = TypeMapper.Load("mysql");

            Assert.True(mysql.TryResolveLogical("datetime", null, out var dateTime));
            Assert.Equal(LogicalType.DateTime, dateTime);

            Assert.True(mysql.TryResolveLogical("timestamp", null, out var timestamp));
            Assert.Equal(LogicalType.DateTimeOffset, timestamp);
        }

        [Fact]
        public void TryResolveLogical_ShouldMapPostgreSqlSmallintToInt8()
        {
            var pg = TypeMapper.Load("postgresql");

            // types.xml 中 Int8/Int16 同落 SMALLINT；业务模型的 tinyint 源统一按 Int8 表达，
            // 反向解析必须钉死为 Int8，否则无变化的 MODIFY 会被误判为收窄。
            Assert.True(pg.TryResolveLogical("smallint", null, out var logical));
            Assert.Equal(LogicalType.Int8, logical);
        }
    }
}
