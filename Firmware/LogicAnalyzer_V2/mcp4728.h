/** @file mcp4728.h
 *  @brief
 *
 *  @author turchenkov@gmail.com
 *  @bug
 *  @date 2026-03-08
 */
/*! file mcp4728.h
 * Copyright (c) 2026-03-08 turchenkov@gmail.com
 * Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
 * associated documentation files (the "Software"), to deal in the Software without restriction,
 * including without limitation the rights to use, copy, modify, merge, publish, distribute,
 * sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
 * furnished to do so, subject to the following conditions:
 *
 * The above copyright notice and this permission notice shall be included in all copies or
 * substantial portions of the Software.
 *
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
 * INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR
 * PURPOSE AND NONINFRINGEMENT.
 * IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR
 * OTHER LIABILITY,  WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR
 * IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
*/

#ifndef MCP4728_H
#define MCP4728_H

#ifdef __cplusplus
extern "C" {
#endif

#include <stdint.h>
#include <stddef.h>
#include <limits.h>
#include <stdbool.h>

typedef enum MCP4728_CMD
{
    FAST_WRITE = 0x00,
    MULTI_WRITE = 0x40,
    SINGLE_WRITE = 0x58,
    SEQ_WRITE = 0x50,
    SELECT_VREF = 0x80,
    SELECT_GAIN = 0xC0,
    SELECT_PWRDOWN = 0xA0
} MCP4728_CMD;

typedef enum MCP4728_DAC_CH { A, B, C, D } MCP4728_DAC_CH;
typedef enum MCP4728_VREF { VDD, INTERNAL_2_048V } MCP4728_VREF;
typedef enum MCP4728_PWR_DOWN { NORMAL, GND_1KOHM, GND_100KOHM, GND_500KOHM } MCP4728_PWR_DOWN;
typedef enum MCP4728_GAIN { X1, X2 } MCP4728_GAIN;

struct Wire_t;

extern struct Wire_t *wire_;

struct Wire_t *newWire(uint8_t addr);

uint8_t getVref_ch(uint8_t ch);
uint8_t getVref_eep(uint8_t ch);

uint8_t getGain_eep(uint8_t ch);
uint8_t getGain_ch(uint8_t ch);

uint8_t getPowerDown_eep(uint8_t ch);
uint8_t getPowerDown_ch(uint8_t ch);

uint16_t getDACData_eep(uint8_t ch);
uint16_t getDACData_ch(uint8_t ch);

/**
 * @brief readRegisters
 */
void readRegisters(void);

/**
 * @brief selectGain
 * @param a
 * @param b
 * @param c
 * @param d
 * @return 0
 */
size_t selectGain(MCP4728_GAIN a, MCP4728_GAIN b, MCP4728_GAIN c, MCP4728_GAIN d);

/**
 * @brief selectPowerDown
 * @param a
 * @param b
 * @param c
 * @param d
 * @return
 */
size_t selectPowerDown(MCP4728_PWR_DOWN a, MCP4728_PWR_DOWN b, MCP4728_PWR_DOWN c, MCP4728_PWR_DOWN d);

/**
 * @brief selectVref
 * @param a
 * @param b
 * @param c
 * @param d
 * @return
 */
size_t selectVref(MCP4728_VREF a, MCP4728_VREF b, MCP4728_VREF c, MCP4728_VREF d);

/**
 * @brief analogWrite
 * @param a
 * @param b
 * @param c
 * @param d
 * @param b_eep
 * @return
 */
uint8_t analogWrite(uint16_t a, uint16_t b, uint16_t c, uint16_t d, bool b_eep);


#ifdef __cplusplus
}
#endif

#endif // MCP4728_H
/************************************** End of the file *******************************************/
